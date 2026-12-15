# TiMe 文案指南

依據 Apple 的寫作原則整理，TiMe 的所有介面文字都照這份寫，中英文都適用。

## 原則（附 Apple 出處）

1. **清楚優先，不耍聰明。** 標籤以清楚為先，不要為了可愛或巧妙犧牲清楚。（HIG Writing）
2. **刪掉多餘的字。** 刪掉贅字、重複和不必要的形容詞。如果有好處，先講好處，再講要做的事。（Apple UX writing team Q&A、WWDC22 Writing for interfaces）
3. **標題直接說發生了什麼事。** 不要用「錯誤」「注意」這類空泛標題，標題最多兩行。（HIG Alerts）
4. **按鈕寫結果，用動詞。** 一到兩個字，從動詞開始。不要用「好／是／否」，除非整個提醒只是在告知。（HIG Alerts、HIG Buttons）
5. **不要只告知、沒有動作的提醒。** 如果沒有可以做的事，就不要跳出來，改成在膠囊上安靜顯示。（HIG Alerts）
6. **同一件事不重複提醒。** 提醒一再重複，使用者會乾脆把所有提醒都關掉。（HIG Notifications）
7. **不要顯示敏感資訊。** 跳出來的時候，旁邊可能有人。視窗標題、網頁內容都不要放進提醒。（HIG Notifications）
8. **規則選一套，就全部一致。**（HIG Writing）
9. **輔助功能標籤不要重複元件類型。** 例如不要寫「開始按鈕」，螢幕閱讀器自己會唸「按鈕」。（WWDC19 Writing Great Accessibility Labels）

## TiMe 自己加的規則

- **不教使用者怎麼操作。** 不寫「點這裡」「按住可以…」「提示：」。如果覺得需要說明，代表介面要改，不是要加字。
- **中文**：全形標點；按鈕和標籤結尾不加句號；任務名稱用「」框起來；數字和中文之間加半形空格（23 分鐘）。
- **英文**：按鈕用 Title Case（Not Now），標題和內文用句子大小寫（Sentence case）。
- **「取消」只用來取消**，不拿來當「不要」。拒絕提議時，中文用「現在不要」，英文用「Not Now」，跟 Apple 一樣。
- **時間**：中文用「23 分鐘」「1 小時 5 分」，時刻用 24 小時制「15:12」；英文用「23 min」「3:12 PM」。
- **主按鈕放在右邊，而且要是安全的選擇。** 使用者不理提醒時，採用的預設結果不能讓資料消失。

## 寫好之後自我檢查

- [ ] 標題只看一眼就懂嗎？
- [ ] 每個按鈕單獨念出來，都知道按下去會發生什麼嗎？
- [ ] 有沒有哪句話在教使用者怎麼操作？
- [ ] 有沒有可以刪掉的字？
- [ ] 中文和英文的意思一致嗎？

## 來源

- [HIG: Writing](https://developer.apple.com/design/human-interface-guidelines/writing)
- [HIG: Alerts](https://developer.apple.com/design/human-interface-guidelines/alerts)
- [HIG: Notifications](https://developer.apple.com/design/human-interface-guidelines/notifications)
- [HIG: Buttons](https://developer.apple.com/design/human-interface-guidelines/buttons)
- [WWDC22: Writing for interfaces](https://developer.apple.com/videos/play/wwdc2022/10037/)
- [WWDC25: Make a big impact with small writing changes](https://developer.apple.com/videos/play/wwdc2025/404/)
- [WWDC17: Writing Great Alerts](https://developer.apple.com/videos/play/wwdc2017/813/)
- [Q&A with the Apple UX writing team](https://developer.apple.com/news/?id=5mcfho5g)
- [WWDC19: Writing Great Accessibility Labels](https://developer.apple.com/videos/play/wwdc2019/254)

「現在不要」、全形標點、24 小時制這幾條，是依照 Apple 繁中介面的慣例推定的，上面的來源沒有直接寫到。
