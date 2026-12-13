# Magic Utilities 3.1.6.4 对标分析

分析对象：用户提供的 `MagicUtilities-Setup-3.1.6.4.exe`

分析日期：2026-12-13

目标设备：Apple Magic Mouse 2（A1657）、Apple Magic Keyboard 第一代（A1644）。

## 1. 安装包静态检查（直接证据）

| 项目 | 结果 |
|---|---|
| 文件大小 | 83,137,384 bytes |
| SHA-256 | `90cdd9b04114b9981465305630d3b1030df9865d536bca9f0ad4de494faa1d23` |
| PE 格式 | PE32+ / AMD64 / Windows GUI |
| Inno Setup 数据标识 | `Inno Setup Setup Data (7.1.1)` |
| 资源版本文本 | `Magic Utilities Installer 3.1.6.4` |
| 证书表 | 存在 Authenticode WIN_CERTIFICATE，长度 12,280 bytes |
| 签名证书主体 | Magic Utilities Pty Ltd |
| 证书链信息 | GlobalSign GCC R45 EV CodeSigning CA 2020 → GlobalSign Code Signing Root R45（根证书信任链尚未在当前 Linux 环境完成验证） |

说明：已读取 PE 头、资源字符串和 Authenticode 证书表。PKCS#7 签名使用证书公钥验证成功；独立计算的 PE Authenticode SHA-256 与签名内 SPC 摘要完全一致（`9f72fcc7a00904075658be0263f83686579f2446b053eddd9a73ab7b79af38e7`）。签名叶证书主体为 Magic Utilities Pty Ltd，签发者为 GlobalSign GCC R45 EV CodeSigning CA 2020。当前环境未能完成根证书信任验证；后续 Windows CI 将使用 Windows Authenticode 验证结果交叉确认。安装包采用 Inno Setup 7.1.1，旧版 innoextract 1.9 不支持该版本，因此改用一次性 Windows CI runner 进行隔离安装取证；不会在用户电脑上运行安装程序，也不会将厂商二进制上传到仓库。

## 2. 官方公开功能基线

以下是 Magic Utilities 官方功能页和帮助文档公开描述的能力，不代表这些能力已经从安装包内部逐个验证。

### 2.1 Magic Mouse

- 触摸表面滚动：驱动读取触摸数据，将其转换为 Windows 鼠标滚轮事件。
- 平滑滚动：像素级滚动，而非按文本行跳动。
- 中键：支持鼠标中部单指点击、任意双指点击、宽双指点击、三指点击等模式。
- 水平滑动：浏览器后退/前进。
- 垂直滑动：Windows Task View / 显示桌面。
- Tap to click：官方 FAQ 表示从 3.1.4.6 起支持。
- Sense：调节慢速滚动阈值和快速滑动触发距离，降低误触。
- 触摸报告：官方技术说明称约 90 reports/s，最多 6 指。

边界：官方 FAQ 明确表示当前不支持 Magic Mouse 的 pinch zoom 手势。Windows 下可用 Ctrl+滚轮进行分档缩放，但这不是平滑 pinch。

### 2.2 Magic Keyboard

- 媒体播放键。
- 音量控制键。
- Fn Lock。
- 补齐 Insert、Delete、Home、End、Page Up、Page Down、Print Screen、Scroll Lock、Pause/Break 等标准键。
- Eject 键重新映射。
- Shift、Ctrl、Win、Alt、Fn、Caps Lock、Menu 等修饰键自定义映射。
- Bluetooth 无线和支持设备的 USB 有线连接。
- 电量指示和低电量提醒。

### 2.3 Magic Trackpad（扩展对标范围）

- 单/双/三指点击与轻点。
- 最多三个可配置底部按钮区域。
- 三指拖动和拖动锁定。
- 滚动、快速滑动、虚拟桌面、Task View。
- 灵敏度、静音点击、点击压力、平滑滚动。
- 官方帮助页给出完整手势对照表。

## 3. 官方文档透露的驱动架构

官方 Magic Mouse 帮助说明：设备本身在触摸表面持续输出原始触摸数据；特殊 Windows 设备驱动处理这些数据，再转换成 Windows HID 鼠标事件。也就是说，功能核心不是普通 WinForms UI，也不是只读取普通 Mouse Input 的用户态程序。

官方 Magic Trackpad 帮助还明确描述其驱动是 HID filter driver，并会在 Windows 设备驱动栈中选择较低层级；官方支持文档提到可按设备重新启动/重新安装驱动，并在睡眠唤醒后自动恢复。Bluetooth 初始化文档也描述了平滑滚动初始化、重新配对/重启设备驱动以及特定 Windows 版本的连接保活处理。

官方产品页声明其 Windows 10/11 驱动经过 Microsoft cross-signing，可在 UEFI Secure Boot 开启时运行。这是本项目必须达到的安全基线；不采用 Test Mode、自签名或要求用户关闭 Secure Boot / Memory Integrity 的捷径。

## 3.1 额外协议证据：2026 年 Linux HID 补丁讨论（非 Magic Utilities 内部证据）

2026-07 的 Linux HID 补丁邮件列表提供了值得用于后续验证的型号级线索：

- Magic Mouse 2 / Magic Trackpad 2 的电量可通过 HID Input Report 0x90 的 GET_REPORT 请求取得；蓝牙传输也会响应，但 Linux 原有电量轮询只在 USB 路径启用。
- Magic Mouse 2 的响应格式被报告为 [report_id, status, capacity]。一个公开测试例为 90 04 5f，其中容量为 95%，而不是把状态字节 0x04 误读成 4%。
- 蓝牙 GET_REPORT 需要可睡眠的执行上下文。Linux 补丁将轮询从 timer/atomic context 移到 delayed work；这说明 Windows 侧查询也必须有超时、串行化和设备断开取消，不能在 UI 线程或高频回调里同步轮询。
- 另一组补丁对普通 Magic Keyboard 2021 蓝牙型号启用报告 0x90，并在该型号上测试；作者明确说明只测试了 2021 普通键盘，指纹版、数字键盘版和 2024 版尚未测试。
- 这些补丁没有验证 2015 年 A1644，也没有证明 Windows HIDClass/Apple Bluetooth stack 会向用户态 HidD_GetInputReport 暴露相同 GET_REPORT 能力。

因此，A1657 的电量研究方向应从“等待 Windows 自动提供 BatteryLevel”扩展为“检查 HID 描述符中的 Battery System / AbsoluteStateOfCharge 字段，并在准确的 Input Report 0x90 上做受限 GET_REPORT 试验”。这只是有公开协议依据的候选路径，仍须在 Windows + A1657 实机验证后才能标记支持。A1644 仍无可直接套用的同型号证据。
## 4. 对当前 Magic Control 的差距判断

| 子系统 | 当前项目现状 | 与 Magic Utilities 的关键差距 |
|---|---|---|
| 鼠标设置 UI | 修改 Windows 全局指针速度、左右键交换和滚轮速度；可设置 Apple 双键点击偏好 | 这些属于系统设置，不是 Magic Mouse 触摸功能 |
| 鼠标触控数据 | 诊断读取器只计数并立即清空输入报告，不解析触点 | 缺少设备级原始触控帧获取、触点跟踪、手势状态机 |
| 鼠标手势 | 尚无完整手势引擎 | 缺少滚动模式、Sense 阈值、中键、Tap、水平导航、桌面切换 |
| 键盘 | 仅有全局 Scancode Map 的少量映射 | 缺少 A1644 专用 Fn/媒体键处理、标准键补齐、逐设备配置 |
| 电量 | 仅尝试 Windows 可提供的电量属性；另有 2024 USB-C Magic Mouse 专用试验路径 | A1657/A1644 的可靠协议和低电量通知未实现 |
| 驱动/设备恢复 | 有 HID 枚举和诊断读取 | 缺少签名设备驱动、每设备 restart/reinstall、睡眠恢复与 Bluetooth 初始化管理 |

## 5. 开发路线（按依赖关系排序）

### 阶段 A：安装包提取与驱动取证
1. 使用支持 Inno Setup 7.1.1 的提取器，导出安装清单和全部文件。
2. 对每个 SYS/INF/CAT/DLL/EXE 记录文件名、架构、版本、SHA-256、签名主体和签名链。
3. 从 INF/CAT 建立设备匹配 ID、服务名、类过滤器/设备过滤器、UpperFilters/LowerFilters 关系。
4. 不安装驱动，不运行安装程序；静态审查完成后再决定是否在隔离环境做安装行为观察。

### 阶段 B：A1657 鼠标触控链路
1. 保留当前 Apple 驱动，采集设备节点、驱动栈、HID collection 与 report descriptor 证据。
2. 确定 Magic Utilities 驱动究竟通过何种 filter 层获取触摸帧。
3. 建立独立的触点模型和手势状态机：触点生命周期、坐标/时间戳、滚动阈值、快速 swipe、点击分类、手势冲突处理。
4. 先用可审计的离线测试向量验证解析器和状态机，再做真实设备验证。
5. 只有取得可合法部署、适配 A1657 且正常 Secure Boot 下有效的签名驱动方案，才接入生产路径。

### 阶段 C：A1644 键盘链路
1. 识别标准 HID 键盘报告、Fn/媒体键报告和 Bluetooth 设备节点。
2. 实现逐设备映射配置、Fn Lock、媒体键、缺失标准键映射。
3. 验证与 Windows 输入栈、睡眠唤醒和其他键盘共存；避免只修改全局 Scancode Map。

### 阶段 D：电量和设备维护
1. A1657：按 HID 描述符定位 Battery System / AbsoluteStateOfCharge 字段，确认 Input Report 0x90 的长度与字段偏移，再测试有超时的 GET_REPORT；公开 Linux 补丁给出了 [0x90, status, capacity] 证据，但 Windows 实机仍待验证。
2. A1644：单独取证；不能把 2021 Magic Keyboard 的蓝牙补丁未经验证地套用到 2015 A1644。
3. 只有协议、校验和状态语义明确时才展示百分比；否则明确显示“设备未提供”，不猜数值。
4. 加入每设备连接状态、驱动版本检查、受控重启/重装和低电量提醒。

## 6. 验收规则

- 编译成功不等于设备功能完成。
- 解析器单元测试通过不等于真实硬件兼容。
- 每项功能必须分别标记：未实现、代码完成、协议向量验证、真实设备验证、长期稳定性验证。
- 不安装未经验证的第三方驱动，不覆盖用户现有 Apple 驱动。
- 不要求关闭 Secure Boot、Memory Integrity 或开启 Test Signing。
- 不复制 Magic Utilities 的专有二进制或代码；以可验证协议事实和独立实现为边界。

## 7. 参考资料

- Magic Mouse 功能：<https://magicutilities.net/magic-mouse/features>
- Magic Mouse 滚动和滑动机制：<https://magicutilities.net/magic-mouse/help/scrolling-and-swipes>
- Magic Mouse FAQ（Pinch zoom 支持边界）：<https://magicutilities.net/magic-mouse/faqs>
- Magic Keyboard 功能：<https://magicutilities.net/magic-keyboard/features>
- Magic Trackpad 功能：<https://magicutilities.net/magic-trackpad/features>
- Magic Trackpad 手势表：<https://magicutilities.net/magic-trackpad/help/magic-trackpad-gestures>
- 驱动选项与每设备重新初始化：<https://magicutilities.net/magic-mouse/help/driver-options>
- Bluetooth 初始化设置：<https://magicutilities.net/magic-mouse/help/bluetooth-driver-settings>
- Linux HID 2026-07 补丁：Magic Mouse 2 / Trackpad 2 蓝牙电量 GET_REPORT：<https://lists.openwall.net/linux-kernel/2026/07/14/966>
- Linux HID 2026-07 补丁：Magic Keyboard 2021 蓝牙电量 GET_REPORT：<https://lists.openwall.net/linux-kernel/2026/07/14/963>
- Linux HID 补丁：Magic Mouse 2 report 0x90 的状态字节与容量偏移：<https://lists.openwall.net/linux-kernel/2026/07/12/146>
