# UsbCardReaderInspector

> 轻量级、现代化的 Windows USB 拓扑与**读卡器主控芯片识别工具**（仿 USBTreeView，零第三方依赖，普通用户权限即可运行，全链路 UTF-8 零乱码）。
>
> A lightweight, modern Windows USB topology viewer & **USB card reader controller chip inspector** built with pure Win32 APIs and WPF (zero third-party dependencies, no admin rights required).

---

## 核心特性 (Features)

1. **实时 USB 拓扑树状图（类 USBTreeView）**
   - 直接调用 Windows 底层 `SetupAPI`、`CfgMgr32` 与 `DeviceIoControl`（`IOCTL_USB_GET_NODE_INFORMATION` / `IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX` / `EX_V2`）枚举主机控制器、根集线器、外接集线器及所有端口。
   - 注册 `WM_DEVICECHANGE` 热插拔监听：插入新 USB 读卡器或外设时自动防抖刷新、展开父级路径、选中新节点，并以**绿色高亮 + 「新插入」标签**提示。
   - 支持一键筛选「仅显示读卡器/存储」与「显示空端口」。

2. **读卡器主控芯片智能识别**
   - 内置常见读卡器与存储桥接主控 **VID/PID 速查库**，覆盖：
     - `058F` 台湾安国 Alcor Micro（AU6438 / AU6477 / AU6366 / AU8468 等）
     - `05E3` 台湾创惟 Genesys Logic（GL823 / GL3220 / GL3224 / GL3227 / GL3232S 等）
     - `0BDA` 瑞昱 Realtek（RTS5129 / RTS5159 / RTS5306 / RTS5328 / RTS5329 / RTL9210 等）
     - `14CD` 超科 Super Top（MA8170 / M6116 等）
     - `090C` 慧荣 Silicon Motion（SM32xx / SM331 / SM334 等）
     - 以及智微 JMicron (`152D`)、祥硕 ASMedia (`174C`)、联阳 ITE (`048D`)、威锋 VIA Labs (`2109`)、群联 Phison (`13FE`)、银灿 Innostor (`1F75`) 等 30+ 主控与外设厂商。
   - 结合 **VID 字典 + VID:PID 型号库 + SCSI INQUIRY / USB 描述符型号正则提取**，在右侧详情面板最顶部直接给出推测的主控品牌、芯片型号与识别依据。

3. **免提权读取 USB 描述符与空槽 SCSI INQUIRY**
   - 完整读取 `idVendor (VID)`、`idProduct (PID)`、`bcdDevice`、`bcdUSB`、连接速率、`iManufacturer`、`iProduct`、`iSerialNumber`、配置/接口/端点描述符及最大申请电流。
   - 针对 USB 大容量存储与多合一读卡器（**即使未插入 SD/TF 卡**），通过普通用户权限可用的 `IOCTL_STORAGE_QUERY_PROPERTY` 提取所有逻辑槽位（LUN）的原始 `SCSI Vendor ID`、`Product ID`、`Product Revision`、`Serial Number`、物理磁盘号与盘符状态，并结合 Windows PnP `USBSTOR` 标识交叉校验；若以管理员权限运行，还会额外抓取原始 `SCSI INQUIRY (0x12)` Hex/ASCII 数据。

4. **容量剩余、健康度 (S.M.A.R.T.) 与闪存颗粒识别**
   - **容量与剩余空间**：免提权读取每个槽位的在位状态（精准区分已插卡与空槽位）、总容量、已用/剩余可用容量、标称容量估算、文件系统与卷标，并提供可视化进度条。
   - **健康度 (Health / S.M.A.R.T.)**：支持 `IOCTL_STORAGE_PREDICT_FAILURE` 与 SAT `ATA PASS-THROUGH(16)`（需管理员权限，界面内置一键「以管理员重启」按钮），读取移动 SSD/硬盘盒/支持透传设备的健康度百分比、温度、通电时间及重映射扇区数；遇到屏蔽 CMD56 的 USBSTOR 读卡器会给出明确协议提示。
   - **闪存颗粒 / 介质识别**：支持原生 SD 总线 CID MID 解析、SAT `ATA IDENTIFY` 颗粒体系识别及型号推理；对于桥接层屏蔽底层 Flash ID 的标准 USBSTOR 读卡器提供透明说明。

5. **纯净 UTF-8 与一键复制**
   - 全部源码、界面与导出文本统一使用 UTF-8 / Unicode 处理，彻底避免乱码或问号。
   - 右上角提供 **「一键复制全部信息」** 按钮，一键复制包含主控推测、容量剩余、健康度、颗粒信息、USB 描述符与 SCSI INQUIRY 的完整结构化报告。

---

## 快速编译与运行 (Build & Run)

无需安装 Visual Studio 或下载 NuGet 包，Windows 10 / 11 自带的 .NET Framework 4.x 编译器 (`csc.exe`) 即可在 2 秒内完成编译：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
.\UsbCardReaderInspector.exe
```

### 命令行导出模式（可选）

支持无界面导出当前 USB 拓扑与 SCSI 识别报告到 UTF-8 文本文件：

```powershell
.\UsbCardReaderInspector.exe --dump .\usb_report.txt
```

---

## 项目结构 (Project Structure)

```text
UsbCardReaderInspector/
├── Program.cs          # 入口点、DPI 感知、全局异常保护与 --dump 导出模式
├── MainWindow.cs       # 现代化 WPF 界面、WM_DEVICECHANGE 热插拔监听与绿色高亮
├── UsbEnumerator.cs    # SetupAPI + CfgMgr32 + USB Hub IOCTL + SCSI INQUIRY 底层采集引擎
├── ChipDatabase.cs     # 读卡器主控 VID/PID 字典与 SCSI/描述符芯片型号推断逻辑
├── ReportFormatter.cs  # 纯 UTF-8 完整检测报告格式化器
├── NativeMethods.cs    # Win32 API 结构体与 P/Invoke 声明
├── Models.cs           # 拓扑节点、USB 描述符、SCSI 信息数据模型
├── build.ps1           # 一键离线编译脚本 (x64 WPF)
└── .github/workflows/  # GitHub Actions 自动构建与发布工作流
```

---

## 贡献主控数据 (Contributing)

欢迎提交 PR 或 Issue 补充新的读卡器 `VID:PID`、固件版本号（`bcdDevice`）及对应的实测主控芯片型号（在 [ChipDatabase.cs](ChipDatabase.cs) 中维护）。

## 开源协议 (License)

本项目基于 [GNU General Public License v3.0 (GPL-3.0)](LICENSE) 开源。任何修改或衍生作品在分发时须同样以 GPL-3.0 协议开源并公开源代码。
