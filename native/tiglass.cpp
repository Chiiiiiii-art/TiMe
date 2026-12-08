// tiglass.dll - TiMe 的擬態玻璃宿主。
// 包住 retro7/liquid-glass-windows（MIT）的 lg::Renderer，做兩件函式庫的 lg_host 沒做的事：
//   1. 用 DirectComposition 的 premultiplied-alpha swap chain：玻璃以外完全透明（不是貼一張背景圖）。
//   2. 用 Desktop Duplication 在 GPU 上取得最新桌面畫面當背景，不經 CPU，延遲最低。
// 視窗必須以 WS_EX_NOREDIRECTIONBITMAP 建立，並設定 WDA_EXCLUDEFROMCAPTURE（不讓玻璃拍到自己）。
#define NOMINMAX
#include <windows.h>
#include <d3d11.h>
#include <dxgi1_2.h>
#include <dcomp.h>
#include <wrl/client.h>
#include <algorithm>
#include <string>
#include "liquidglass.h"

using Microsoft::WRL::ComPtr;

struct Tex
{
    ComPtr<ID3D11Texture2D> tex;
    ComPtr<ID3D11ShaderResourceView> srv;
    int w = 0, h = 0;
};

struct tg_host
{
    HWND hwnd = nullptr;
    ComPtr<ID3D11Device> dev;
    ComPtr<ID3D11DeviceContext> ctx;
    ComPtr<IDXGIOutput1> output;
    ComPtr<IDXGIOutputDuplication> dupl;
    RECT mon{};                       // 被複製的螢幕在桌面座標中的位置
    ComPtr<IDXGISwapChain1> swap;
    ComPtr<ID3D11RenderTargetView> rtv;
    ComPtr<IDCompositionDevice> dcomp;
    ComPtr<IDCompositionTarget> target;
    ComPtr<IDCompositionVisual> visual;
    Tex scene;                        // 整個螢幕的最新畫面
    Tex crop;                         // 視窗背後那一塊
    Tex overlay;                      // 文字與圖示（premultiplied BGRA）
    bool haveOverlay = false, haveDesktop = false;
    int w = 0, h = 0;
    lg::Renderer glass;
    std::string err;
};

static thread_local std::string g_err;
static int Fail(tg_host* h, HRESULT hr, const char* what)
{
    char b[256];
    wsprintfA(b, "%s failed (0x%08X)", what, (unsigned)hr);
    g_err = b;
    if (h) h->err = b;
    return hr < 0 ? hr : -1;
}

// BGRA 貼圖；srgb=true 時讀取會解碼成線性色（玻璃需要線性色的背景）
static HRESULT MakeTex(ID3D11Device* dev, Tex& t, int w, int h, bool srgb)
{
    if (t.tex && t.w == w && t.h == h) return S_OK;
    t = Tex{};
    D3D11_TEXTURE2D_DESC d{};
    d.Width = (UINT)w; d.Height = (UINT)h; d.MipLevels = 1; d.ArraySize = 1;
    d.Format = DXGI_FORMAT_B8G8R8A8_TYPELESS; d.SampleDesc.Count = 1;
    d.BindFlags = D3D11_BIND_SHADER_RESOURCE;
    HRESULT hr = dev->CreateTexture2D(&d, nullptr, &t.tex);
    if (FAILED(hr)) return hr;
    D3D11_SHADER_RESOURCE_VIEW_DESC s{};
    s.Format = srgb ? DXGI_FORMAT_B8G8R8A8_UNORM_SRGB : DXGI_FORMAT_B8G8R8A8_UNORM;
    s.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D; s.Texture2D.MipLevels = 1;
    hr = dev->CreateShaderResourceView(t.tex.Get(), &s, &t.srv);
    if (FAILED(hr)) return hr;
    t.w = w; t.h = h;
    return S_OK;
}

static HRESULT Resize(tg_host* h, int w, int hgt)
{
    if (w == h->w && hgt == h->h && h->rtv) return S_OK;
    h->rtv.Reset();
    HRESULT hr = h->swap->ResizeBuffers(2, (UINT)w, (UINT)hgt, DXGI_FORMAT_B8G8R8A8_UNORM, 0);
    if (FAILED(hr)) return hr;
    ComPtr<ID3D11Texture2D> bb;
    hr = h->swap->GetBuffer(0, IID_PPV_ARGS(&bb));
    if (FAILED(hr)) return hr;
    hr = h->dev->CreateRenderTargetView(bb.Get(), nullptr, &h->rtv);
    if (FAILED(hr)) return hr;
    h->w = w; h->h = hgt;
    return MakeTex(h->dev.Get(), h->crop, w, hgt, true);
}

// 找出視窗所在的螢幕與驅動它的顯示卡（Desktop Duplication 只能在那張卡上做）
static HRESULT OpenOutput(tg_host* h, ComPtr<IDXGIAdapter1>& adapterOut)
{
    HMONITOR mon = MonitorFromWindow(h->hwnd, MONITOR_DEFAULTTOPRIMARY);
    ComPtr<IDXGIFactory1> fac;
    HRESULT hr = CreateDXGIFactory1(IID_PPV_ARGS(&fac));
    if (FAILED(hr)) return hr;
    ComPtr<IDXGIAdapter1> ad;
    for (UINT i = 0; fac->EnumAdapters1(i, &ad) != DXGI_ERROR_NOT_FOUND; i++)
    {
        ComPtr<IDXGIOutput> o;
        for (UINT j = 0; ad->EnumOutputs(j, &o) != DXGI_ERROR_NOT_FOUND; j++)
        {
            DXGI_OUTPUT_DESC od;
            o->GetDesc(&od);
            if (od.Monitor == mon)
            {
                h->mon = od.DesktopCoordinates;
                adapterOut = ad;
                return o.As(&h->output);
            }
            o.Reset();
        }
        ad.Reset();
    }
    return E_FAIL;
}

// 取最新桌面畫面。回傳 true = 背後畫面有更新
static bool Acquire(tg_host* h)
{
    if (!h->dupl && FAILED(h->output->DuplicateOutput(h->dev.Get(), &h->dupl))) return false;
    DXGI_OUTDUPL_FRAME_INFO fi{};
    ComPtr<IDXGIResource> res;
    HRESULT hr = h->dupl->AcquireNextFrame(0, &fi, &res);
    if (hr == DXGI_ERROR_WAIT_TIMEOUT) return false;
    if (FAILED(hr)) { h->dupl.Reset(); return false; } // 解析度變更、鎖定畫面等：下次重建
    bool fresh = fi.LastPresentTime.QuadPart != 0 || !h->haveDesktop;
    if (fresh)
    {
        ComPtr<ID3D11Texture2D> tex;
        if (SUCCEEDED(res.As(&tex)))
        {
            D3D11_TEXTURE2D_DESC d;
            tex->GetDesc(&d);
            if (SUCCEEDED(MakeTex(h->dev.Get(), h->scene, (int)d.Width, (int)d.Height, true)))
            {
                h->ctx->CopyResource(h->scene.tex.Get(), tex.Get());
                h->haveDesktop = true;
            }
        }
    }
    h->dupl->ReleaseFrame();
    return fresh;
}

extern "C" __declspec(dllexport) const char* tg_last_error() { return g_err.c_str(); }

extern "C" __declspec(dllexport) tg_host* tg_create(HWND hwnd)
{
    auto* h = new tg_host();
    h->hwnd = hwnd;
    HRESULT hr;
    ComPtr<IDXGIAdapter1> ad;
    if (FAILED(hr = OpenOutput(h, ad))) { Fail(h, hr, "find monitor output"); delete h; return nullptr; }
    D3D_FEATURE_LEVEL fl[] = {D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0};
    if (FAILED(hr = D3D11CreateDevice(ad.Get(), D3D_DRIVER_TYPE_UNKNOWN, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT, fl, 2,
                                      D3D11_SDK_VERSION, &h->dev, nullptr, &h->ctx)))
    { Fail(h, hr, "D3D11CreateDevice"); delete h; return nullptr; }

    ComPtr<IDXGIDevice1> dxgiDev;
    h->dev.As(&dxgiDev);
    ComPtr<IDXGIFactory2> fac2;
    ad->GetParent(IID_PPV_ARGS(&fac2));
    RECT rc; GetClientRect(hwnd, &rc);
    DXGI_SWAP_CHAIN_DESC1 sd{};
    sd.Width = (UINT)std::max(1L, rc.right); sd.Height = (UINT)std::max(1L, rc.bottom);
    sd.Format = DXGI_FORMAT_B8G8R8A8_UNORM; sd.SampleDesc.Count = 1;
    sd.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT; sd.BufferCount = 2;
    sd.Scaling = DXGI_SCALING_STRETCH; sd.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
    sd.AlphaMode = DXGI_ALPHA_MODE_PREMULTIPLIED; // 玻璃以外是真的透明
    if (FAILED(hr = fac2->CreateSwapChainForComposition(h->dev.Get(), &sd, nullptr, &h->swap)))
    { Fail(h, hr, "CreateSwapChainForComposition"); delete h; return nullptr; }
    if (FAILED(hr = DCompositionCreateDevice(dxgiDev.Get(), IID_PPV_ARGS(&h->dcomp))) ||
        FAILED(hr = h->dcomp->CreateTargetForHwnd(hwnd, TRUE, &h->target)) ||
        FAILED(hr = h->dcomp->CreateVisual(&h->visual)) ||
        FAILED(hr = h->visual->SetContent(h->swap.Get())) ||
        FAILED(hr = h->target->SetRoot(h->visual.Get())) ||
        FAILED(hr = h->dcomp->Commit()))
    { Fail(h, hr, "DirectComposition"); delete h; return nullptr; }
    if (FAILED(hr = h->glass.Initialize(h->dev.Get())))
    { Fail(h, hr, h->glass.LastError()); delete h; return nullptr; }
    h->w = h->h = 0;
    if (FAILED(hr = Resize(h, (int)sd.Width, (int)sd.Height))) { Fail(h, hr, "Resize"); delete h; return nullptr; }
    return h;
}

extern "C" __declspec(dllexport) void tg_destroy(tg_host* h) { delete h; }

// 預設值（iOS 27 外觀），讓 C# 不用自己抄一份
extern "C" __declspec(dllexport) void tg_defaults(lg::Shape* s, lg::Material* m)
{
    *s = lg::Shape{};
    *m = lg::MaterialFor(lg::Look::Ios27);
}

// 文字與圖示圖層：premultiplied BGRA，視窗大小
extern "C" __declspec(dllexport) int tg_set_overlay(tg_host* h, const void* px, int w, int hgt, int stride)
{
    if (!px) { h->haveOverlay = false; return 0; }
    HRESULT hr = MakeTex(h->dev.Get(), h->overlay, w, hgt, false);
    if (FAILED(hr)) return Fail(h, hr, "overlay texture");
    h->ctx->UpdateSubresource(h->overlay.tex.Get(), 0, nullptr, px, (UINT)stride, 0);
    h->haveOverlay = true;
    return 0;
}

// 取桌面、畫玻璃、呈現。force=0 時背後沒變就不畫。回傳 1 = 有畫，0 = 略過，<0 = 錯誤
extern "C" __declspec(dllexport) int tg_frame(tg_host* h, const lg::Shape* shapes, int count, const lg::Material* mat,
                                              float frost, float scale, int force)
{
    bool changed = Acquire(h);
    if (!h->haveDesktop) return 0;
    if (!changed && !force) return 0;

    RECT rc; GetClientRect(h->hwnd, &rc);
    int w = std::max(1L, rc.right), hgt = std::max(1L, rc.bottom);
    HRESULT hr = Resize(h, w, hgt);
    if (FAILED(hr)) return Fail(h, hr, "Resize");

    // 從整個螢幕剪出視窗背後那一塊（螢幕外的部分保持上一張）
    POINT o{0, 0}; ClientToScreen(h->hwnd, &o);
    int sx = o.x - h->mon.left, sy = o.y - h->mon.top;
    int l = std::max(0, sx), t = std::max(0, sy);
    int r = std::min(h->scene.w, sx + w), b = std::min(h->scene.h, sy + hgt);
    if (r > l && b > t)
    {
        D3D11_BOX box{(UINT)l, (UINT)t, 0, (UINT)r, (UINT)b, 1};
        h->ctx->CopySubresourceRegion(h->crop.tex.Get(), 0, (UINT)(l - sx), (UINT)(t - sy), 0, h->scene.tex.Get(), 0, &box);
    }

    float clear[4] = {0, 0, 0, 0};
    h->ctx->ClearRenderTargetView(h->rtv.Get(), clear);
    h->glass.PrepareBackdrop(h->ctx.Get(), h->crop.srv.Get(), w, hgt, frost, scale);
    lg::DrawParams p;
    p.target = h->rtv.Get(); p.width = w; p.height = hgt; p.scale = scale;
    p.overlay = h->haveOverlay && h->overlay.w == w && h->overlay.h == hgt ? h->overlay.srv.Get() : nullptr;
    p.premultipliedSrgbOutput = true;
    h->glass.Draw(h->ctx.Get(), p, shapes, count, *mat);
    hr = h->swap->Present(1, 0);
    if (FAILED(hr)) return Fail(h, hr, "Present");
    return 1;
}

// ---- 離屏渲染（--demo 用）：給一張背景圖，把玻璃畫上去後讀回 CPU，不需要視窗、不碰螢幕 ----
struct Offscreen
{
    ComPtr<ID3D11Device> dev;
    ComPtr<ID3D11DeviceContext> ctx;
    Tex bg, overlay;
    ComPtr<ID3D11Texture2D> target, staging;
    ComPtr<ID3D11RenderTargetView> rtv;
    int w = 0, h = 0;
    lg::Renderer glass;
};
static Offscreen* g_off;

// bg / overlay / out：BGRA，w*h，stride = w*4。overlay 為 premultiplied，可為 NULL
extern "C" __declspec(dllexport) int tg_offscreen(const void* bg, const void* overlay, int w, int hgt,
                                                  const lg::Shape* shapes, int count, const lg::Material* mat,
                                                  float frost, float scale, void* out)
{
    HRESULT hr;
    if (!g_off)
    {
        auto* o = new Offscreen();
        D3D_FEATURE_LEVEL fl[] = {D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0};
        if (FAILED(hr = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT, fl, 2,
                                          D3D11_SDK_VERSION, &o->dev, nullptr, &o->ctx)))
        { delete o; return Fail(nullptr, hr, "D3D11CreateDevice"); }
        if (FAILED(hr = o->glass.Initialize(o->dev.Get()))) { int r = Fail(nullptr, hr, o->glass.LastError()); delete o; return r; }
        g_off = o;
    }
    Offscreen* o = g_off;
    if (o->w != w || o->h != hgt)
    {
        o->rtv.Reset(); o->target.Reset(); o->staging.Reset();
        D3D11_TEXTURE2D_DESC d{};
        d.Width = (UINT)w; d.Height = (UINT)hgt; d.MipLevels = 1; d.ArraySize = 1;
        d.Format = DXGI_FORMAT_B8G8R8A8_TYPELESS; d.SampleDesc.Count = 1;
        d.BindFlags = D3D11_BIND_RENDER_TARGET;
        if (FAILED(hr = o->dev->CreateTexture2D(&d, nullptr, &o->target))) return Fail(nullptr, hr, "target");
        D3D11_RENDER_TARGET_VIEW_DESC rd{};
        rd.Format = DXGI_FORMAT_B8G8R8A8_UNORM_SRGB; rd.ViewDimension = D3D11_RTV_DIMENSION_TEXTURE2D;
        if (FAILED(hr = o->dev->CreateRenderTargetView(o->target.Get(), &rd, &o->rtv))) return Fail(nullptr, hr, "rtv");
        d.BindFlags = 0; d.Usage = D3D11_USAGE_STAGING; d.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
        if (FAILED(hr = o->dev->CreateTexture2D(&d, nullptr, &o->staging))) return Fail(nullptr, hr, "staging");
        o->w = w; o->h = hgt;
    }
    if (FAILED(hr = MakeTex(o->dev.Get(), o->bg, w, hgt, true))) return Fail(nullptr, hr, "bg");
    o->ctx->UpdateSubresource(o->bg.tex.Get(), 0, nullptr, bg, (UINT)w * 4, 0);
    if (overlay)
    {
        if (FAILED(hr = MakeTex(o->dev.Get(), o->overlay, w, hgt, false))) return Fail(nullptr, hr, "overlay");
        o->ctx->UpdateSubresource(o->overlay.tex.Get(), 0, nullptr, overlay, (UINT)w * 4, 0);
    }
    o->ctx->CopyResource(o->target.Get(), o->bg.tex.Get()); // 背景先鋪上，玻璃再以 premultiplied over 疊上去
    o->glass.PrepareBackdrop(o->ctx.Get(), o->bg.srv.Get(), w, hgt, frost, scale);
    lg::DrawParams p;
    p.target = o->rtv.Get(); p.width = w; p.height = hgt; p.scale = scale;
    p.overlay = overlay ? o->overlay.srv.Get() : nullptr;
    o->glass.Draw(o->ctx.Get(), p, shapes, count, *mat);
    o->ctx->CopyResource(o->staging.Get(), o->target.Get());
    D3D11_MAPPED_SUBRESOURCE m;
    if (FAILED(hr = o->ctx->Map(o->staging.Get(), 0, D3D11_MAP_READ, 0, &m))) return Fail(nullptr, hr, "Map");
    for (int y = 0; y < hgt; y++) memcpy((char*)out + (size_t)y * w * 4, (char*)m.pData + (size_t)y * m.RowPitch, (size_t)w * 4);
    o->ctx->Unmap(o->staging.Get(), 0);
    return 0;
}
