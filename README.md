# DrawBoard：把 Android 手機當成 Windows 繪圖板

**繁體中文** | [English](README.en.md)

用 USB 線把手機接到電腦，在手機上用手指（或觸控筆）寫字，電腦上就會出現筆跡。
主要用途：在電腦上手寫數學。

```
手機 App ──TCP 127.0.0.1:38500──▶ adb reverse ──USB──▶ 電腦端 DrawBoardHost ──▶ Windows 筆輸入（Windows Ink）
```

- **一指寫字**，**兩指拖曳捲動**頁面
- 電腦端用 `InjectSyntheticPointerInput` 模擬一支 Windows 筆，瀏覽器、OneNote、小畫家都會把它當成筆
- 筆注入失敗時自動改用滑鼠模擬
- 寫字區域跟著滑鼠游標（也可以改成整個螢幕或框選的區域），手機只對應那一塊，字比較好控制
- 寫字區域的電腦畫面會即時傳回手機，看著手機就能寫

| 資料夾 | 內容 |
|---|---|
| `android-app/` | 手機 App（Kotlin） |
| `pc-host/` | 電腦端系統匣程式（C# / .NET 8 WinForms） |

---

## 1. 需要準備的東西

**電腦（Windows 10 1809 以上，建議 Windows 11）**

| 用途 | 需要安裝 |
|---|---|
| 執行電腦端 | [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（要建置的話；只執行發佈好的 exe 不需要） |
| 和手機溝通 | [Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools)（裡面的 `adb.exe`） |
| 建置手機 App | JDK 17 + Android SDK（最簡單：安裝 [Android Studio](https://developer.android.com/studio)，它會一起裝好） |

**手機**：Android 8.0 以上，一條可以傳資料的 USB 線（有些線只能充電）。

---

## 2. 在手機上開啟「開發人員選項」與「USB 偵錯」

1. 打開 **設定 → 關於手機**（三星：設定 → 關於手機 → 軟體資訊）。
2. 連續點 **版本號碼** 7 次，看到「你已成為開發人員」。
3. 回到設定，找到 **開發人員選項**（通常在「系統」底下，三星在設定最下面）。
4. 開啟 **USB 偵錯**。
5. 用 USB 線接上電腦，手機會跳出「允許 USB 偵錯嗎？」→ 勾選「一律允許這部電腦」→ **允許**。

確認是否成功（在 platform-tools 資料夾裡開 PowerShell）：

```powershell
.\adb devices
```

看到一行 `xxxxxxxx    device` 就代表成功。

---

## 3. 建置並安裝手機 App

### 用 Gradle 建置

第一次建置前，先告訴 Gradle Android SDK 在哪裡。Android Studio 預設裝在 `%LOCALAPPDATA%\Android\Sdk`，在 `android-app/` 裡建立 `local.properties`：

```properties
sdk.dir=C\:\\Users\\你的使用者名稱\\AppData\\Local\\Android\\Sdk
```

（或設定環境變數 `ANDROID_HOME` 指向同一個資料夾。）

然後：

```powershell
cd android-app
.\gradlew.bat assembleDebug
```

產生的 APK 在 `android-app/app/build/outputs/apk/debug/app-debug.apk`。

> 也可以直接用 Android Studio 開啟 `android-app` 資料夾，按「Run」就會建置並安裝到手機上。

### 用 adb 安裝到手機

```powershell
adb install -r android-app\app\build\outputs\apk\debug\app-debug.apk
```

`-r` 表示覆蓋安裝（更新時保留資料）。安裝後手機上會出現「DrawBoard 繪圖板」。

---

## 4. 啟動電腦端

**最簡單：雙擊資料夾裡的 `啟動DrawBoard.bat`。** 它會先建置電腦端（只重新編譯有改過的部分），再啟動程式；已經在執行的話就不會重複啟動。沒有安裝 .NET SDK 但已經建置過，也能直接啟動。

也可以用命令列：

```powershell
cd pc-host
dotnet run --project PcHost -c Release
```

或發佈成一個 exe（之後不用再裝 .NET 也能執行）：

```powershell
dotnet publish pc-host\PcHost -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o pc-host\publish
```

產生 `pc-host\publish\DrawBoardHost.exe`。可以把 `platform-tools` 資料夾整個複製到 exe 旁邊，程式會優先使用它。

### 系統匣圖示

啟動後右下角系統匣會出現一個圓形的筆圖示（可能藏在「^」裡）。**左鍵或右鍵點它**都會開選單。

| 圖示顏色 | 意思 |
|---|---|
| 🔴 紅色 | 找不到 adb，或 adb 出錯 |
| ⚪ 灰色 | 沒有偵測到手機／手機未授權 |
| 🟠 橘色 | 手機已接上，等待手機 App 連線 |
| 🟢 綠色 | 已連線，筆模式 |
| 🔵 藍色 | 已連線，滑鼠模式（備援） |

選單功能：
- **無線連線…**：無線偵錯配對與手動連線（見下方「無線連線」）
- **以滑鼠為中心**（預設）：寫字區域以滑鼠游標為中心。移動實體滑鼠後，下一筆就以新位置為中心；寫字途中區域固定不動
- **區域大小**：以滑鼠為中心時，寫字區域的寬度（螢幕寬度的 20% / 30% / 40% / 60%）
- **對應整個螢幕**：選擇要對應哪一個螢幕
- **框選寫字區域…**：畫面變暗後拖曳出一塊範圍。範圍會自動調整成手機畫面的比例（金色框），手機只對應這一塊
- **使用框選的寫字區域**：在「框選區域」和「整個螢幕」之間切換
- **顯示目前寫字區域**：閃一下金色外框
- **在手機上顯示畫面**（預設開啟）：把寫字區域的電腦畫面即時傳到手機上當背景，看著手機就能寫
- **強制使用滑鼠模式**：筆模式有問題時手動改用滑鼠
- **開啟記錄檔**：`%APPDATA%\DrawBoard\pchost.log`，出問題時看這裡
- **結束**

設定存在 `%APPDATA%\DrawBoard\settings.json`。

### 連線順序

順序不重要：電腦端每 2 秒檢查一次 USB 裝置並自動執行 `adb reverse tcp:38500 tcp:38500`，手機 App 每秒嘗試連線一次。
USB 拔掉再插回、或任一端重開，都會自動接回。手機 App 左上角綠點代表已連線。

### 無線連線（不接 USB 線）

需要 Android 11 以上，手機和電腦連同一個 Wi-Fi。

1. 手機：**開發人員選項 → 無線偵錯** → 開啟。
2. 電腦：系統匣 → **無線連線…**。
3. 手機：點 **「使用配對碼配對裝置」**，把畫面上的「IP 位址:連接埠」和 6 位數配對碼填進對話框 → **配對**。這一步每台電腦只要做一次。
4. 配對完成後，電腦端會用 mDNS 自動找到同一個 Wi-Fi 裡的手機並連上，之後手機 App 就會自動接上。

- 無線偵錯每次重新開啟，連線埠都會變；電腦端會自動找到新的連接埠，不用再輸入。
- 自動連不上時，可以在對話框下半部手動輸入「無線偵錯」主畫面上的 IP 位址和連接埠（和配對用的不同）→ **連線**。
- 同時有 USB 和無線時，優先使用 USB。系統匣的 adb 狀態會顯示目前是「USB」還是「無線」。
- 無線的延遲比 USB 多一點（約 5–20 ms，而且比較不穩定），手機投影也比較吃頻寬；Wi-Fi 不好時可以把 `settings.json` 的 `StreamFps` 降到 15。
- 沒接 USB 不會充電，長時間使用要注意電量。

---

## 5. 寫數學的建議設定

手機螢幕只有大約 7×15 cm。如果對應到整個 27 吋螢幕，手的小抖動會被放大 4~5 倍，很難寫小字。

**預設是「以滑鼠為中心」**：
1. 用滑鼠把游標移到要開始寫字的位置。
2. 在手機上寫。手機畫面中央對應到游標位置，手機的左右上下對應到游標周圍的一塊區域。
3. 要換地方寫，就移動實體滑鼠，下一筆會以新位置為中心。
4. 字太大或太小：系統匣 → **區域大小** 調整（比例越小，字越小、越好控制）。

> 程式只會因為「實體滑鼠移動」而重新置中，筆輸入本身造成的游標移動不算。
> 如果你用滑鼠點了工具列（例如換顏色），記得把滑鼠移回要寫的地方再下筆。

也可以改用 **框選寫字區域**，固定在頁面上的一塊範圍：系統匣 → **框選寫字區域…** → 拖出範圍。寫滿了就用 **兩指拖曳** 捲動頁面。

### 在手機上看著電腦畫面寫

電腦端會把「寫字區域」的畫面每秒最多 30 張傳到手機上，鋪滿手機螢幕。因為寫字區域的比例和手機畫面一樣，手指點在手機畫面上的哪裡，電腦上的筆就落在那裡。

- 以滑鼠為中心時，移動滑鼠，手機上的畫面就跟著移動。
- 手機上會先畫出**橘色**的即時筆跡，電腦畫出來的筆跡約 50–100 ms 後才會出現在投影上。
- 畫面是放大後的，字會有點糊。把「區域大小」調大（40–60%）會比較清楚，但字也會寫得比較小。
- 可以在 `settings.json` 調整 `StreamFps`（每秒張數，預設 30）和 `StreamQuality`（JPEG 品質，預設 75）。
- 不想要投影：系統匣取消勾選「在手機上顯示畫面」。

手機 App 的手勢：
- **一指**：寫字。壓力固定（手指沒有真正的壓力值）。
- **兩指同時放下再拖曳**：捲動電腦上的頁面（送出滑鼠滾輪，方向和手機上捲動頁面一樣）。
- 每一筆開頭會先等約 60 ms，用來判斷你是不是要用兩指捲動，所以不會先畫出一個點。
- 接觸面積很大的觸碰（手掌）會被忽略；寫字途中多出來的手指也會被忽略。
- 手機上會短暫顯示淡出的筆跡，用來確認手機有收到觸控。

---

## 6. 測試是否正常

### 第一步：用小畫家確認筆輸入

1. 開啟 Windows 內建的 **小畫家**，選「鉛筆」或「筆刷」。
2. 把滑鼠移到小畫家的畫布上（以滑鼠為中心模式），或用 **框選寫字區域** 框選畫布。
3. 在手機上寫字，小畫家上應該出現筆跡。
4. 系統匣選單的「模式」應該是 **筆模式（Windows Ink）**。

### 第二步：在 Claude 白板寫字

1. 在瀏覽器或 Claude 桌面版打開白板，選擇手繪／畫筆工具。
2. 把滑鼠移到要寫字的位置。
3. 一指寫字、兩指捲動。

> **注意**：網頁是否把筆輸入畫成線，取決於白板本身有沒有「自由手繪」工具。可以先用滑鼠按住拖曳試試看，如果滑鼠也畫不出線，就是白板不支援手繪，需要改用 OneNote、Xournal++、Microsoft Whiteboard 這類支援手寫的軟體。

### （選擇性）用 Krita 測試觸控筆壓力

只有用觸控筆（例如 S Pen）時才有真正的壓力值。Krita：**設定 → 設定 Krita → 繪圖板設定** → 選 **Windows 8+ 指標輸入（Windows Ink）**，然後用筆刷輕重寫寫看，線條粗細應該會改變。

---

## 7. 常見問題

### adb 找不到裝置（`adb devices` 是空的）
- 換一條 USB 線（很多線只能充電），或換一個 USB 孔（直接插主機，不要經過 USB Hub）。
- 確認手機的 **USB 偵錯** 已開啟。
- 手機下拉通知 → 點「USB 用途」→ 改成 **檔案傳輸 / MTP**。
- 部分品牌（小米、OPPO 等）還要在開發人員選項裡開啟「USB 偵錯（安全性設定）」或「USB 安裝」。
- Windows 沒有驅動：三星裝 [Samsung USB Driver](https://developer.samsung.com/android-usb-driver)，其他品牌可以試 Google USB Driver（Android Studio 的 SDK Manager 裡可以裝）。

### 顯示 unauthorized（未授權）
- 看手機螢幕，應該有「允許 USB 偵錯嗎？」對話框，按 **允許**（勾選一律允許）。
- 沒看到對話框：開發人員選項 → **撤銷 USB 偵錯授權** → 拔掉 USB 再插回。
- 還是不行：在 PowerShell 執行 `adb kill-server`，再重新插線。

### 手機 App 一直顯示「等待電腦端連線」
- 確認電腦端程式有在執行（系統匣有圖示），並且圖示是橘色或綠色。
- 看系統匣選單的 adb 狀態是否為「已連接」。
- 防火牆不會影響（連線只走 127.0.0.1 和 USB），但如果其他程式佔用了 38500 埠，選單會顯示「無法監聽連接埠」。可以在 `settings.json` 改 `Port`（手機端的埠目前寫在 `Protocol.kt` 的 `PORT`，兩邊要一致）。

### 無線連線連不上
- 確認手機和電腦在同一個 Wi-Fi（有些路由器的「訪客網路」或「AP 隔離」會讓裝置互相看不到）。
- 配對時，手機上的配對畫面要保持開著；配對碼和「配對用的連接埠」只在那個畫面有效。
- 手機休眠或換 Wi-Fi 後連線會斷，電腦端會自動重連；如果「無線偵錯」被系統自動關掉（MIUI 常見），要回開發人員選項重新開啟。
- Windows 防火牆第一次可能會詢問是否允許 adb 存取網路，請允許「私人網路」。

### 延遲高、筆跡不跟手
- 直接插電腦主機的 USB 孔，避免 Hub 和延長線。
- 關閉手機的省電模式；有些手機省電時會降低觸控取樣率。
- 手機設定裡把螢幕更新率設成最高（90/120 Hz）。
- 電腦端開著很多吃 CPU 的程式也會影響，可以看工作管理員。

### 筆的位置和手指位置對不起來
- 程式維持手機畫面比例，所以寫字區域會在框選的範圍裡置中（金色框才是實際範圍）。用「顯示目前寫字區域」確認。
- 換了螢幕排列或解析度後，重新框選一次。

### 系統匣顯示「滑鼠模式（筆注入失敗）」
- 筆注入需要 Windows 10 1809 以上。
- 打開記錄檔，看 `InjectSyntheticPointerInput 失敗：錯誤碼 …` 的數字，回報給開發者。
- 滑鼠模式下一樣能寫字，只是程式會把它當成滑鼠拖曳。

### 在管理員權限的程式裡沒反應
Windows 不允許一般程式把輸入送進「以系統管理員身分執行」的程式。必要時，電腦端也用系統管理員身分執行。

---

## 8. 技術說明

### 為什麼電腦端用 C# 而不是 Python
- `InjectSyntheticPointerInput` 用到的 `POINTER_TYPE_INFO` 是有 union、需要精確對齊的結構。C# 用 `StructLayout` 搭配 P/Invoke 寫得清楚又好檢查；Python ctypes 很容易寫錯而且錯了很難查。
- WinForms 內建系統匣（`NotifyIcon`）、多螢幕資訊、Per-Monitor DPI，不用另外裝套件。
- 可以發佈成單一 exe，使用者不用裝 Python。

### 通訊協定（小端序，TCP_NODELAY）

手機 → 電腦：

| 訊息 | 長度 | 內容 |
|---|---|---|
| PEN | 18 | `u8 1`、`u8 action`、`u8 tool`、`u8 buttons`、`u16 x`、`u16 y`、`u16 pressure`（0~1 × 65535）、`i8 tiltX`、`i8 tiltY`、`u16 rotation`、`u32 時間(ms)` |
| HELLO | 10 | `u8 2`、`"DRWB"`、`u8 版本`、`u16 畫面寬`、`u16 畫面高` |
| HEARTBEAT | 1 | `u8 3`（閒置時每 500 ms） |
| SCROLL | 5 | `u8 4`、`i16 dx`、`i16 dy`（單位 1/8 dp） |

電腦 → 手機：
- `STATUS`（2 bytes：`u8 0x10`、`u8 模式`），每 500 ms 一次兼作心跳
- `FRAME`（`u8 0x11`、`u32 長度`、JPEG 資料）：寫字區域的畫面；長度 0 代表清除畫面

任一邊 3 秒沒收到資料就斷線重連。

action：0 落筆、1 移動、2 提筆、3 懸停移動、4 離開感應範圍、5 取消
tool：0 手指、1 觸控筆、2 橡皮擦、3 滑鼠

### 檔案

```
android-app/app/src/main/java/com/drawboard/pad/
  MainActivity.kt   全螢幕沉浸、螢幕常亮、橫式
  PadView.kt        畫面、狀態、淡出筆跡
  Gestures.kt       MotionEvent → 訊息（歷史點、懸停、一指寫/兩指捲、手掌過濾）
  Connection.kt     socket、佇列、心跳、自動重連
  Protocol.kt       封包編碼
pc-host/PcHost/
  TrayApp.cs        系統匣選單與狀態
  AdbManager.cs     找 adb、監看裝置、adb reverse、無線偵錯自動連線
  WirelessDialog.cs 無線偵錯配對／手動連線對話框
  PadServer.cs      TCP server、解析封包
  InputRouter.cs    筆模式 / 滑鼠模式切換、捲動
  PenInjector.cs    PT_PEN 合成筆注入
  MouseInjector.cs  SendInput 滑鼠與滾輪
  ScreenMapper.cs   螢幕選擇、等比對應
  RegionPicker.cs   框選寫字區域、顯示區域外框
  MouseWatcher.cs   低階滑鼠掛鉤：偵測實體滑鼠移動（以滑鼠為中心）
  ScreenStreamer.cs 擷取寫字區域、壓成 JPEG 傳到手機
  Native/NativeMethods.cs  Win32 宣告
```

---

## 之後要加的功能

- 手機 App 設定頁：切換直式／橫式、只接受觸控筆、手指壓力、手掌判定大小
- 電腦端：捲動速度設定、開機自動啟動
