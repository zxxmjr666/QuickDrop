# ⚡ QuickDrop (快传)

![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D6)
[![Binary Size](https://img.shields.io/badge/Binary%20Size-~124%20KB-success)](./QuickDrop.exe)
![Dependencies](https://img.shields.io/badge/Dependencies-Zero%20(Native%20WPF)-blueviolet)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](./LICENSE)

**QuickDrop (快传)** is an ultra-lightweight (~124 KB), zero-dependency, single-file native Windows desktop app for high-speed LAN file, folder, and clipboard transfers—complete with automatic peer discovery, offline QR code generation, and a built-in web portal for browser-based transfers.

**快传 QuickDrop** 是一款仅 **~124 KB**、零外部依赖、免安装单文件的原生 Windows 局域网高速互传桌面应用。支持局域网设备自动发现、多文件与整文件夹满速流式直传、双向剪贴板文字同步、离线二维码扫码以及内置网页快传端。

![QuickDrop Screenshot](assets/screenshot.png)

---

## ✨ Key Features | 核心特性

- **📦 Single-File & Zero Install (单文件绿色免安装)**  
  Compiled into a single `~124 KB` native WPF executable (`QuickDrop.exe`) using the built-in Windows `.NET Framework 4.x` runtime. No extra DLLs, no installer, and no Administrator rights required to launch.
- **🚀 Gigabit+ Streaming Engine (满速流式传输，不限大小)**  
  Powered by raw `TcpClient`/`TcpListener` HTTP/1.1 streaming with a `1 MB` sequential I/O buffer and `TCP_NODELAY`. Transfers multi-gigabyte files and deeply nested folders with minimal memory footprint (`< 30 MB` RAM) while bypassing system HTTP proxies.
- **📁 Recursive Folder Transfer (整文件夹结构直传)**  
  Drag and drop entire folders (or pick via the modern Windows Explorer dialog) to stream all nested subdirectories directly without waiting for slow ZIP compression.
- **🔍 Smart Multi-NIC LAN Discovery (智能多网卡局域网发现)**  
  Automatically filters out virtual/TUN adapters (e.g., Clash/Mihomo TUN, WSL, VMware) and broadcasts across physical Wi-Fi/Ethernet interfaces using dynamic subnet broadcast (`IP | ~Mask`), IPv4 multicast (`239.255.88.88:5887`), and manual IP direct connect.
- **🌐 Built-in Web Portal & Zero-USB Bootstrap (内置网页端 & 免 U 盘分发)**  
  Serves a responsive web UI at `http://<LAN-IP>:5888` with a built-in vector QR code:
  - Send files/folders, download shared files, and sync clipboard text from any browser (Windows, macOS, Linux, iOS, Android).
  - Click **"⬇ 下载 Windows 桌面端 (.exe)"** in the browser on a second Windows PC to download `QuickDrop.exe` directly over LAN—no USB drive needed.
- **🛡️ Safe File Handling (防覆盖与断点保护)**  
  Streams incoming files to `.qdpart` temporary files first and automatically renames duplicates (`file (1).ext`) so existing files are never corrupted or overwritten.

---

## 🚀 Quick Start | 快速上手

### 1. Launch | 启动软件
Download and double-click **`QuickDrop.exe`** on your Windows 10/11 PC (from [Releases](https://github.com/zxxmjr666/QuickDrop/releases) or the repo root). Received files default to `Downloads\QuickDrop` (customizable in the UI).

下载并双击运行 **`QuickDrop.exe`** 即可启动，无需安装。接收的文件默认保存在 `Downloads\QuickDrop`（可在界面一键打开或更改目录）。

### 2. Connect Two Computers | 连接第二台设备
- **Desktop ↔ Desktop (推荐：双桌面端互传)**  
  1. On PC A, click **「📱 网页直传 / 二维码」** to view the LAN URL (e.g., `http://192.168.1.10:5888`).
  2. Open that URL in a browser on PC B and click **「⬇ 下载 Windows 桌面端 (.exe)」** to grab `QuickDrop.exe` without a USB stick.
  3. Launch `QuickDrop.exe` on both PCs—they will automatically appear under **「🖥 局域网在线电脑」** within seconds (or enter the peer's IP manually at the bottom-left if router AP isolation blocks UDP broadcast).
- **Desktop ↔ Web Browser / Mobile (桌面端与网页/手机免装直传)**  
  Open `http://<LAN-IP>:5888` (or scan the QR code) on another computer, phone, or tablet on the same Wi-Fi to upload files/folders, send clipboard text, or download files added to **「🌐 网页共享文件」**.

### 3. Firewall Helper | 防火墙一键放行
If Windows classifies your Wi-Fi as a *Public Network* and blocks inbound LAN discovery, click **「🛡 放行防火墙」** in the top-right corner to automatically add inbound rules for `TCP 5888` and `UDP 5887`.

如果两台电脑在同一 Wi-Fi 下但因 Windows“公用网络”防火墙拦截导致搜不到彼此，点击界面右上角 **「🛡 放行防火墙」** 即可一键放行局域网发现与传输端口。

---

## 🏗️ Project Structure | 项目结构

```text
QuickDrop/
├── assets/
│   └── screenshot.png     # Desktop UI preview screenshot
├── src/
│   ├── Program.cs         # Entry point & High-DPI initialization
│   ├── MainWindow.cs      # Modern WPF UI, drag-and-drop & dialogs
│   ├── TransferEngine.cs  # 1 MB buffered raw TCP/HTTP streaming engine
│   ├── LanDiscovery.cs    # Multi-NIC UDP broadcast & multicast discovery
│   ├── WebPortalHtml.cs   # Embedded responsive HTML5/JS web portal
│   ├── QrCodeGenerator.cs # Pure C# ISO/IEC 18004 vector QR encoder
│   ├── FolderPicker.cs    # Windows COM IFileOpenDialog folder picker
│   └── Models.cs          # View models, NIC scoring & config persistence
├── .gitignore             # Git ignore rules
├── app.ico                # Multi-size application icon (32px & 256px)
├── build.ps1              # Zero-SDK PowerShell build script
├── LICENSE                # GNU GPL-3.0 license
├── QuickDrop.exe          # Standalone compiled Windows app (~124 KB)
└── README.md              # Bilingual documentation
```

---

## 🛠️ Build from Source | 源码编译

No Visual Studio or external `.NET SDK` download is required—QuickDrop compiles out-of-the-box on any Windows 10/11 machine using the system's built-in `.NET Framework 4.x` C# compiler (`csc.exe`):

无需安装 Visual Studio 或额外下载 SDK，在任意 Windows 10/11 电脑上使用系统自带的 PowerShell 运行以下命令即可在 1 秒内生成图标并编译出单文件 `QuickDrop.exe`：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

---

## 📡 Network Protocol Overview | 通信协议说明

| Port / Endpoint | Protocol | Purpose |
| :--- | :--- | :--- |
| `UDP 5887` | Broadcast & Multicast (`239.255.88.88`) | Automatic LAN peer heartbeat & instant unicast handshake |
| `TCP 5888` (`GET /`) | HTTP/1.1 | Built-in responsive web transfer portal |
| `TCP 5888` (`GET /download-app`) | HTTP/1.1 | Self-distribution endpoint streaming `QuickDrop.exe` |
| `TCP 5888` (`POST/PUT /api/upload`) | HTTP/1.1 Binary Stream | Zero-copy file & relative-path folder streaming |
| `TCP 5888` (`POST /api/text`) | HTTP/1.1 UTF-8 | Instant clipboard & text message transfer |
| `TCP 5888` (`GET /api/shared`) | HTTP/1.1 JSON | Lists shared files and recent text snippets for web clients |

---

## 📄 License

Released under the [GNU General Public License v3.0 (GPL-3.0)](./LICENSE).
