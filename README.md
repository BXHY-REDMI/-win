# Magic Control 妙控设备管理器

面向 Windows 10/11 的 Apple 妙控鼠标、妙控板和妙控键盘管理工具。界面为简体中文。项目以 Magic Utilities 的设备体验为目标，逐项实现公开、可验证的功能；未经过真实设备验证的能力不会标成已支持。

## 当前功能

- 扫描 Apple USB 和蓝牙 HID 设备，显示型号提示、集合用途及报告长度。单个实体设备可能对应多个 HID 集合。
- 鼠标设置：Windows 全局指针速度、滚动速度、左右键交换；若检测到 Boot Camp 偏好设置，可切换 Apple 双指辅助点按。
- A1657 触控：可向唯一匹配的妙控鼠标 2（A1657）蓝牙集合发送一次性多点触控命令；选择设备后可运行只读诊断。只有真实报告 `0x12` 到达后，才会解析触点和手势。
- 妙控板：可打开 Windows 触控板设置；可从上游下载微软签名的 Windows 11 x64 精确式触控板驱动，验证发布摘要与目录签名，并在用户确认及 Windows 管理员授权后安装。驱动不随程序分发。
- 妙控键盘：提供 Command/Option 与 Win/Alt 的映射切换及恢复。Windows 此映射会影响本机所有键盘，并需注销或重启；目前不支持只映射 A1644，也不解析 Fn 或媒体键。
- 电量：优先读取 Windows 提供的蓝牙电量；A1657 的 HID 报告 `0x90` 仅作实验性只读探测。A1644 电量协议尚未确认，不会猜测百分比。
- 连接恢复：诊断期间设备断开后，会重新扫描；仅当原 PnP 身份、VID/PID 和 HID 用途唯一匹配时自动恢复读取。
- 可选托盘运行和当前用户登录时启动。设置保存在 `%AppData%\MagicControl`。

## 界面

界面按鼠标、键盘和触控板分成独立页面，采用浅色 Windows 控制面板布局。鼠标页展示设备、电量、滚动/点击与手势分区；键盘页展示 F 键、其他键位和修饰键分区。根据 Magic Utilities 截图重做了页面结构和设备示意图；未实现的设备级选项会灰显并说明原因。设备扫描和输入诊断从顶部设备选择器与“查看”菜单进入。

## 使用

1. 启动程序并点击“扫描设备”。
2. 在顶部设备选择器选择鼠标或触控板集合，再从“查看”菜单开始输入诊断。
3. A1657 若未提供 `0x12` 触控报告，程序会显示读取状态，不会伪造触点或手势。
4. 修改系统级鼠标或键盘设置前阅读提示；键盘映射会影响所有键盘。

原始 HID 报告只在内存中短暂处理，随后清除，不写日志或文件。程序不会安装未签名驱动，不会要求关闭 Secure Boot、内存完整性或启用测试签名，也不会替换已安装的 Apple 驱动。

## 与 Magic Utilities 的差距

目前已具备中文桌面界面、设备枚举、系统鼠标设置、有限的 A1657 报告解析路径、Windows 妙控板 PTP 驱动安装入口、电量读取和连接诊断恢复。以下能力仍未完成或未验收：A1657 平滑触摸滚动和真实手势体验、A1644 独立按键/Fn/媒体键配置、A1644 电量协议、低电量提醒，以及本项目自有驱动的 Microsoft 正式签名。详情见[功能与验证表](docs/FEATURE_SUPPORT_MATRIX.md)。

Magic Utilities 安装包仅用于静态对标。其专有程序和驱动未复制、未安装、未重新分发。

## 构建

需要 .NET 8 SDK 和 Windows x64。运行协议测试：

```powershell
dotnet restore src/MagicControl.sln
dotnet build src/MagicControl.sln --configuration Release
dotnet run --project tests/MagicControl.ProtocolTests/MagicControl.ProtocolTests.csproj --configuration Release
```

GitHub Actions 会构建自包含便携版和 Inno Setup 用户级安装版，并上传构建产物。设备协议、手感、连接稳定性和驱动签名必须分别进行真实验收；CI 通过不代表硬件兼容。

## 项目状态

- 目标平台：Windows 10/11 x64。
- 技术栈：C#、.NET 8、Windows Forms、HID/SetupAPI。
- 当前版本：0.1.0 开发版。
- 当前没有选择软件许可证。
