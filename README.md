<p align="center"><img src="docs/logo.png" width="128" alt="TiMe logo"></p>

<h1 align="center">TiMe</h1>

<p align="center"><b>A floating liquid glass timer. Tracks your hours, ready out of the box.</b></p>

<p align="center"><img src="docs/demo.gif" alt="TiMe demo"><br><a href="docs/demo.mp4">Watch in full HD (MP4)</a></p>

## Features

- **Liquid glass.** Apple-style translucent glass that refracts and tints whatever is behind it. Text turns light or dark to stay readable.
- **Always on top.** Never steals focus. Drag it anywhere and it stays there.
- **Hover to control.** Start, pause, reset, finish or discard. No shortcuts to learn.
- **Every session logged.** Browse by day, week or month, fix a forgotten stop, and export to CSV.
- **Survives restarts.** A running timer picks up where it left off, even after a reboot.
- **Tasks, not just timers.** Connect a task source and today's tasks are one tap away, grouped by category. Finished sessions write their time back on their own. See [docs/task-source.md](docs/task-source.md).
- **Gentle reminders.** A quiet nudge when you open a work app, step away, drift off, linger on a distracting site, or an event begins. Each one is optional.
- **English and Traditional Chinese.** Follows your Windows language.
- **Settings.** Font, size, text color, glass tint, accent color, seconds, status dot, and a mirrored mode that opens toward the left. Find it under More > Settings.

| Records | New timer |
|---|---|
| ![Records](docs/records.png) | ![New timer](docs/new-timer.png) |

## Install

Download `TiMe.exe` from [Releases](../../releases/latest) and run it. One file, and it updates itself.

Needs Windows 10 or 11 (64-bit).

## Build

```powershell
git clone --recursive https://github.com/Chiiiiiii-art/TiMe
native\build.bat      # 1. tiglass.dll (glass renderer), needs Visual Studio C++ build tools
.\build.ps1           # 2. TiMe.exe with tiglass.dll embedded, using the csc.exe in Windows
```

Useful flags:

```powershell
.\TiMe.exe --selftest            # run the logic self-tests
.\TiMe.exe --lang en             # force English (or zh)
.\TiMe.exe --render C:\out       # render the UI to PNGs, nothing shown on screen
.\TiMe.exe --demo C:\out         # render the demo video frames and logo offscreen
```

To turn the `--demo` frames into a video, run `ffmpeg -framerate 30 -i C:\out\frames\f%04d.png -pix_fmt yuv420p demo.mp4`.

> Screenshot tools can't capture the pill. It excludes itself from screen capture so the glass never samples its own reflection, so use `--demo` to make visuals.

## Your data

Sessions are saved to `%APPDATA%\TiMe\log.tsv`, a tab-separated file. Nothing leaves your machine unless you connect a task source.

## Credits

The glass renderer is [liquid-glass-windows](https://github.com/retro7/liquid-glass-windows) by retro7 (MIT), vendored in `vendor/`.

## License

[MIT](LICENSE)

---

## 中文說明

**液態玻璃計時器。開箱即用，輕鬆記錄每小時。**

### 功能

- **擬態玻璃**：Apple 風格的半透明玻璃，會折射並透出背後的畫面。文字依背景自動轉深或轉淺，保持清楚。
- **永遠置頂**：不搶焦點。拖到哪裡就停在哪裡。
- **滑過就能操作**：開始、暫停、重設、完成、捨棄，不用記快捷鍵。
- **每段都有記錄**：依日、週、月檢視，忘了停可以補改，也能匯出 CSV。
- **重開機不中斷**：計時中關閉或重開機，下次接著算。
- **任務，不只是計時**：連上任務來源，今天的任務依類別排好，點一下就開始。完成的時間會自動寫回。詳見 [docs/task-source.md](docs/task-source.md)。
- **輕聲提醒**：開啟工作程式、離開座位、分心、停留在娛樂網站太久、行程開始時，輕輕提醒一下。每一項都能關。
- **繁中與英文**：跟著 Windows 語言切換。

![記錄](docs/records-zh.png)

### 安裝

從 [Releases](../../releases/latest) 下載 `TiMe.exe`，直接執行。只有一個檔案，會自動更新。

需要 Windows 10 或 11（64 位元）。資料存在 `%APPDATA%\TiMe\log.tsv`，除非你連上任務來源，否則不會上傳。
