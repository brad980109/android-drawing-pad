# DrawBoard: use an Android phone as a Windows drawing pad

[繁體中文](README.md) | **English**

Connect your phone to your PC with a USB cable, write on the phone with a finger (or stylus), and the strokes appear on the PC.
Main use case: handwriting math on a Windows computer.

```
Phone app ──TCP 127.0.0.1:38500──▶ adb reverse ──USB──▶ PC host (DrawBoardHost) ──▶ Windows pen input (Windows Ink)
```

- **One finger writes**, **two fingers drag to scroll** the page
- The PC host injects a virtual Windows pen with `InjectSyntheticPointerInput`; browsers, OneNote and Paint all treat it as a real pen
- Falls back to mouse emulation automatically if pen injection fails
- The writing area follows your mouse cursor (or a chosen monitor / framed region), so small handwriting stays controllable
- The PC screen under the writing area is streamed back to the phone, so you can look at the phone while writing

| Folder | Contents |
|---|---|
| `android-app/` | Phone app (Kotlin) |
| `pc-host/` | PC tray app (C# / .NET 8 WinForms) |

> The app UI is currently in Traditional Chinese. Menu items are given below as **English name** (中文標籤) so you can find them.

---

## 1. Requirements

**PC (Windows 10 1809 or later, Windows 11 recommended)**

| Purpose | Install |
|---|---|
| Run the PC host | [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (needed to build; not needed for a published self-contained exe) |
| Talk to the phone | [Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools) (`adb.exe`) |
| Build the phone app | JDK 17 + Android SDK (easiest: install [Android Studio](https://developer.android.com/studio)) |

**Phone**: Android 8.0 or later, and a USB cable that carries data (some cables are charge-only).

---

## 2. Enable Developer options and USB debugging on the phone

1. Open **Settings → About phone** (Samsung: Settings → About phone → Software information).
2. Tap **Build number** 7 times until you see "You are now a developer".
3. Go back to Settings and open **Developer options** (usually under "System"; on Samsung it is at the bottom of Settings).
4. Turn on **USB debugging**.
5. Plug the phone into the PC. When "Allow USB debugging?" appears, check "Always allow from this computer" and tap **Allow**.

Check it worked (open PowerShell in the platform-tools folder):

```powershell
.\adb devices
```

A line like `xxxxxxxx    device` means you're set.

---

## 3. Build and install the phone app

### Build with Gradle

Before the first build, tell Gradle where the Android SDK is. Android Studio installs it to `%LOCALAPPDATA%\Android\Sdk` by default. Create `android-app/local.properties`:

```properties
sdk.dir=C\:\\Users\\YOUR_USER_NAME\\AppData\\Local\\Android\\Sdk
```

(Or set the `ANDROID_HOME` environment variable to the same folder.)

Then:

```powershell
cd android-app
.\gradlew.bat assembleDebug
```

The APK is written to `android-app/app/build/outputs/apk/debug/app-debug.apk`.

> You can also open the `android-app` folder in Android Studio and press **Run** to build and install in one step.

### Install with adb

```powershell
adb install -r android-app\app\build\outputs\apk\debug\app-debug.apk
```

`-r` reinstalls over an existing copy and keeps its data. The app shows up on the phone as "DrawBoard 繪圖板".

---

## 4. Start the PC host

**Easiest: double-click `啟動DrawBoard.bat` in the project folder** (the name means "Start DrawBoard"). It builds the PC host first (only recompiling what changed), then starts it, and won't start a second copy if it's already running. If the .NET SDK isn't installed but the host was built before, it just starts it.

Or from the command line:

```powershell
cd pc-host
dotnet run --project PcHost -c Release
```

Or publish a single exe that runs without .NET installed:

```powershell
dotnet publish pc-host\PcHost -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o pc-host\publish
```

This produces `pc-host\publish\DrawBoardHost.exe`. If you copy the whole `platform-tools` folder next to the exe, the host uses that adb first.

### Tray icon

After starting, a round pen icon appears in the system tray (it may be hidden under "^"). **Left- or right-click** it to open the menu.

| Icon color | Meaning |
|---|---|
| 🔴 Red | adb not found, or an adb error |
| ⚪ Gray | No phone detected / phone not authorized |
| 🟠 Orange | Phone plugged in, waiting for the phone app |
| 🟢 Green | Connected, pen mode |
| 🔵 Blue | Connected, mouse mode (fallback) |

Menu items:
- **Wireless connection…** (無線連線…): pair over wireless debugging, or connect manually (see "Wireless connection" below)
- **Follow mouse** (以滑鼠為中心, default): the writing area is centered on the mouse cursor. After you move the physical mouse, the next stroke uses the new position; the area stays fixed while you write
- **Area size** (區域大小): width of the writing area in follow-mouse mode — 20% / 30% / 40% / 60% of the screen width
- **Map whole screen** (對應整個螢幕): map the phone to an entire monitor
- **Frame writing area…** (框選寫字區域…): the screen dims; drag out a rectangle. It is adjusted to the phone's aspect ratio (gold frame), and the phone maps only to that area
- **Use framed area** (使用框選的寫字區域): switch between the framed area and the whole screen
- **Show current area** (顯示目前寫字區域): briefly flashes a gold outline
- **Show screen on phone** (在手機上顯示畫面, on by default): streams the PC screen under the writing area to the phone as its background
- **Force mouse mode** (強制使用滑鼠模式): use mouse emulation if pen mode misbehaves
- **Open log** (開啟記錄檔): `%APPDATA%\DrawBoard\pchost.log` — check here when something goes wrong
- **Exit** (結束)

Settings are stored in `%APPDATA%\DrawBoard\settings.json`.

### Connection order

Order doesn't matter. The PC host checks for USB devices every 2 seconds and runs `adb reverse tcp:38500 tcp:38500` automatically; the phone app retries the connection every second.
Unplugging and replugging USB, or restarting either side, reconnects automatically. A green dot in the top-left of the phone app means connected.

### Wireless connection (no USB cable)

Requires Android 11 or later, with the phone and PC on the same Wi-Fi network.

1. Phone: **Developer options → Wireless debugging** → turn it on.
2. PC: tray → **Wireless connection…** (無線連線…).
3. Phone: tap **Pair device with pairing code**, then enter the "IP address:port" and 6-digit code shown there into the dialog → **Pair** (配對). You only do this once per PC.
4. After pairing, the PC host uses mDNS to find the phone on the same Wi-Fi and connects automatically; the phone app then connects by itself.

- Wireless debugging picks a new port every time it is turned on; the host finds the new port automatically, so you don't need to re-enter it.
- If auto-connect doesn't work, enter the IP address and port shown on the main "Wireless debugging" screen (not the pairing port) in the lower half of the dialog → **Connect** (連線).
- When both USB and wireless are available, USB is preferred. The tray's adb status shows whether you're on "USB" or "無線" (wireless).
- Wireless adds a little latency (about 5–20 ms, and less steady) and the screen stream uses more bandwidth; on weak Wi-Fi, lower `StreamFps` in `settings.json` to 15.
- The phone doesn't charge without USB, so watch the battery during long sessions.

---

## 5. Recommended setup for writing math

A phone screen is only about 7 × 15 cm. Mapped onto a whole 27" monitor, every small wobble of your hand is magnified 4–5×, which makes small handwriting hard.

**The default is "follow mouse":**
1. Move the mouse cursor to where you want to start writing.
2. Write on the phone. The center of the phone maps to the cursor, and the phone's edges map to an area around it.
3. To write somewhere else, move the physical mouse; the next stroke is centered on the new position.
4. Writing too big or too small? Tray → **Area size**. A smaller percentage means smaller, more controllable writing.

> Only *physical* mouse movement re-centers the area; cursor movement caused by the pen input itself is ignored.
> If you click a toolbar with the mouse (e.g. to change color), move the mouse back to where you want to write before the next stroke.

Alternatively, use **Frame writing area** to pin the area to a fixed part of the page: Tray → **Frame writing area…** → drag a rectangle. When it fills up, **drag with two fingers** to scroll the page.

### Write while looking at the phone

The PC host streams the writing area to the phone at up to 30 frames per second, filling the phone screen. Because the area has the same aspect ratio as the phone, wherever you touch on the phone is exactly where the pen lands on the PC.

- In follow-mouse mode, the picture on the phone moves as you move the mouse.
- The phone draws an **orange** live stroke immediately; the PC's own ink appears in the stream about 50–100 ms later.
- The stream is magnified, so text looks a bit soft. A larger **Area size** (40–60%) is sharper, but your writing comes out smaller.
- Tune `StreamFps` (frames per second, default 30) and `StreamQuality` (JPEG quality, default 75) in `settings.json`.
- Don't want the stream? Uncheck **Show screen on phone** in the tray menu.

Gestures in the phone app:
- **One finger**: write. Pressure is fixed (fingers don't report real pressure).
- **Two fingers down together, then drag**: scroll the page on the PC (sent as mouse wheel; same direction as scrolling on the phone).
- Each stroke waits about 60 ms at the start to see whether a second finger follows, so a scroll gesture never leaves a stray dot.
- Very large contacts (palms) are ignored, as are extra fingers that touch down while you are writing.
- The phone briefly shows a fading trail so you can confirm it received your touch.

---

## 6. Testing

### Step 1: confirm pen input in Paint

1. Open Windows **Paint** and pick the pencil or a brush.
2. Move the mouse over the canvas (follow-mouse mode), or use **Frame writing area** on the canvas.
3. Write on the phone; strokes should appear in Paint.
4. The tray menu's mode line should read **Pen mode (Windows Ink)** (筆模式（Windows Ink）).

### Step 2: write in a browser whiteboard

1. Open your whiteboard in the browser and choose its freehand / pen tool.
2. Put the mouse where you want to write.
3. Write with one finger, scroll with two.

> **Note**: whether a web page draws pen input as lines depends on the page having a freehand drawing tool. Try dragging with the mouse first — if the mouse can't draw lines either, the whiteboard doesn't support freehand, and you'll need an app that does, such as OneNote, Xournal++ or Microsoft Whiteboard.

### (Optional) test stylus pressure in Krita

Real pressure values only come from a phone with an active stylus (e.g. S Pen). In Krita: **Settings → Configure Krita → Tablet settings** → choose **Windows 8+ Pointer Input (Windows Ink)**, then draw with a brush using light and heavy strokes; the line width should change.

---

## 7. Troubleshooting

### adb doesn't see the phone (`adb devices` is empty)
- Try another USB cable (many are charge-only) or another port (plug straight into the PC, not a hub).
- Make sure **USB debugging** is on.
- On the phone, pull down the notification shade → tap "USB" → choose **File transfer / MTP**.
- Some brands (Xiaomi, OPPO, …) also need "USB debugging (Security settings)" or "Install via USB" enabled in Developer options.
- Missing Windows driver: Samsung phones need the [Samsung USB Driver](https://developer.samsung.com/android-usb-driver); for other brands try the Google USB Driver (installable from Android Studio's SDK Manager).

### Device shows as `unauthorized`
- Look at the phone: there should be an "Allow USB debugging?" dialog. Tap **Allow** (and check "Always allow").
- No dialog? Developer options → **Revoke USB debugging authorizations** → unplug and replug.
- Still stuck? Run `adb kill-server` in PowerShell, then replug.

### The phone app keeps saying "waiting for PC" (等待電腦端連線)
- Make sure the PC host is running (tray icon present) and the icon is orange or green.
- Check that the adb line in the tray menu says it is connected.
- The firewall isn't involved (traffic only goes over 127.0.0.1 and USB). If another program is using port 38500, the menu shows a "cannot listen on port" error. You can change `Port` in `settings.json` (the phone side's port is `PORT` in `Protocol.kt`; both must match).

### Wireless connection fails
- Make sure the phone and PC are on the same Wi-Fi (guest networks and "AP isolation" on some routers stop devices from seeing each other).
- Keep the pairing screen open on the phone while pairing; the pairing code and pairing port only work while it's shown.
- The connection drops when the phone sleeps or changes Wi-Fi; the host reconnects automatically. If the system turned "Wireless debugging" off by itself (common on MIUI), turn it back on in Developer options.
- Windows Firewall may ask whether adb can access the network the first time; allow it on private networks.

### High latency / strokes lag behind
- Plug directly into a USB port on the PC; avoid hubs and extension cables.
- Turn off battery saver on the phone; some phones lower the touch sampling rate in power-saving mode.
- Set the phone's refresh rate to the highest option (90/120 Hz).
- Heavy CPU load on the PC also hurts; check Task Manager.

### Pen position doesn't line up with the finger
- The host keeps the phone's aspect ratio, so a framed area is centered inside what you dragged (the gold frame is the real area). Use **Show current area** to check.
- After changing monitor layout or resolution, frame the area again.

### Tray says "mouse mode (pen injection failed)"
- Pen injection requires Windows 10 1809 or later.
- Open the log and look for the number in `InjectSyntheticPointerInput 失敗：錯誤碼 …` (error code), and report it.
- Writing still works in mouse mode; apps just see a mouse drag instead of a pen.

### Nothing happens in apps running as administrator
Windows doesn't let a normal program send input to a program "Run as administrator". If needed, run the PC host as administrator too.

---

## 8. Technical notes

### Why C# instead of Python for the PC host
- `InjectSyntheticPointerInput` takes a `POINTER_TYPE_INFO`, a union-based struct that must be laid out exactly. C# `StructLayout` + P/Invoke keeps that explicit and easy to verify; Python ctypes is easy to get subtly wrong and hard to debug.
- WinForms has the tray icon (`NotifyIcon`), multi-monitor info and Per-Monitor DPI built in — no extra packages.
- It publishes to a single exe, so users don't need Python installed.

### Protocol (little-endian, TCP_NODELAY)

Phone → PC:

| Message | Bytes | Fields |
|---|---|---|
| PEN | 18 | `u8 1`, `u8 action`, `u8 tool`, `u8 buttons`, `u16 x`, `u16 y`, `u16 pressure` (0–1 × 65535), `i8 tiltX`, `i8 tiltY`, `u16 rotation`, `u32 time (ms)` |
| HELLO | 10 | `u8 2`, `"DRWB"`, `u8 version`, `u16 view width`, `u16 view height` |
| HEARTBEAT | 1 | `u8 3` (every 500 ms when idle) |
| SCROLL | 5 | `u8 4`, `i16 dx`, `i16 dy` (units of 1/8 dp) |

PC → phone:
- `STATUS` (2 bytes: `u8 0x10`, `u8 mode`), sent every 500 ms; doubles as a heartbeat
- `FRAME` (`u8 0x11`, `u32 length`, JPEG data): the writing-area picture; length 0 clears it

Either side drops the connection and reconnects after 3 seconds without data.

action: 0 down, 1 move, 2 up, 3 hover move, 4 hover exit, 5 cancel
tool: 0 finger, 1 stylus, 2 eraser, 3 mouse

### Files

```
android-app/app/src/main/java/com/drawboard/pad/
  MainActivity.kt   immersive full screen, keep screen on, landscape
  PadView.kt        drawing surface, status, fading trail, streamed frame
  Gestures.kt       MotionEvent → messages (historical points, hover,
                    one-finger write / two-finger scroll, palm rejection)
  Connection.kt     socket, send queue, heartbeat, auto-reconnect, frame decoding
  Protocol.kt       packet encoding
pc-host/PcHost/
  TrayApp.cs        tray menu and status
  AdbManager.cs     find adb, watch devices, adb reverse, wireless auto-connect
  WirelessDialog.cs wireless debugging pairing / manual connect dialog
  PadServer.cs      TCP server, packet parsing
  InputRouter.cs    pen / mouse mode switching, scrolling
  PenInjector.cs    PT_PEN synthetic pen injection
  MouseInjector.cs  SendInput mouse and wheel
  ScreenMapper.cs   monitor selection, aspect-preserving mapping, follow mouse
  RegionPicker.cs   frame the writing area, flash the area outline
  MouseWatcher.cs   low-level mouse hook: detect physical mouse movement
  ScreenStreamer.cs capture the writing area, encode JPEG, send to phone
  Native/NativeMethods.cs  Win32 declarations
```

---

## Planned

- Phone app settings screen: portrait / landscape, stylus-only input, finger pressure, palm size threshold
- PC host: scroll speed setting, start with Windows
- English UI
