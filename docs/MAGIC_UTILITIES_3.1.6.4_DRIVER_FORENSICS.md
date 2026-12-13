# Magic Utilities 3.1.6.4 — 安装包与驱动架构取证报告

分析对象：用户提供的 `MagicUtilities-Setup-3.1.6.4.exe`  
目标设备：Magic Mouse 2 A1657、Magic Keyboard 第一代 A1644  
范围：PE / Authenticode / Inno Setup 7.1.1 包结构 / 内嵌 INF、CAT、SYS 静态提取与签名验证  
原则：不在用户电脑运行安装程序；不复制或再分发 Magic Utilities 专有二进制。

## 1. 结论先行

**已从安装包中直接提取并确认：Magic Utilities 3.1.6.4 内含针对 A1657 和 A1644 的专用 HID 内核过滤驱动。**

它不是只靠普通用户态程序读取鼠标输入：

- Magic Mouse 使用 `MagicMouse.sys` + `MagicMouse.inf` + `MagicMouse.cat`。
- Magic Keyboard 使用 `MagicKeyboard.sys` + `MagicKeyboard.inf` + `MagicKeyboard.cat`。
- 两个 INF 都把相应设备的 `LowerFilters` 设置为专用过滤驱动服务。
- 驱动包的 CAT 由 **Microsoft Windows Hardware Compatibility Publisher** 签名；PKCS#7 签名验证通过。
- INF 明确匹配用户设备的 Bluetooth Classic hardware ID：A1657 PID `0269`、A1644 PID `0267`。
- 包内同时有 x64 与 ARM64 驱动包。

这解释了为什么当前 Magic Control 的普通用户态 HID 读取器无法替代它：关键原始触控/键盘扩展输入是在设备栈过滤层处理的。

## 2. 安装包身份与签名

| 项目 | 结果 |
|---|---|
| 文件大小 | 83,137,384 bytes |
| SHA-256 | `90cdd9b04114b9981465305630d3b1030df9865d536bca9f0ad4de494faa1d23` |
| PE | PE32+ / AMD64 / Windows GUI |
| Inno Setup | 7.1.1 |
| 产品资源版本 | Magic Utilities Installer 3.1.6.4 |
| Authenticode 签名主体 | Magic Utilities Pty Ltd |
| 证书链 | GlobalSign GCC R45 EV CodeSigning CA 2020 → GlobalSign Code Signing Root R45 |
| PE Authenticode 摘要 | 独立计算 SHA-256 与签名中的 SPC 摘要一致 |
| PKCS#7 | 使用签名证书公钥验证成功 |

安装包的 PE Authenticode 签名覆盖摘要为：

`9f72fcc7a00904075658be0263f83686579f2446b053eddd9a73ab7b79af38e7`

当前 Linux 环境完成了签名密码学验证，但没有把 GlobalSign 根证书链与 Windows 根证书存储做最终系统级信任判定。驱动 CAT 的 Microsoft 签名情况另见第 5 节。

## 3. Inno Setup 7.1.1 容器结构

从 PE resource ID 11111 读取到 64 字节 Inno Setup offset table：

| 字段 | 值 |
|---|---:|
| Offset table version | 2 |
| TotalSize | 83,125,101 |
| Offset1（文件数据区） | 1,583,616 |
| Offset0（设置/文件索引区） | 79,924,128 |
| OffsetEXE（内嵌 Setup 程序） | 81,347,214 |
| UncompressedSizeEXE | 7,997,944 |
| Table CRC32 | `0xD3B05311`，重算一致 |

文件实际大小与容器 TotalSize 相差 12,283 bytes，对应末尾 Authenticode 证书表及其对齐填充。

Inno Setup 7.1.1 加密头的 `EncryptionUse=0`，该安装包没有启用安装内容加密。文件数据区从 Offset1 到 Offset0，解析出 46 个独立 `zlb\x1a` LZMA payload stream；其中直接识别出六组驱动包文件（x64/ARM64 各三组），以及应用程序和语言资源流。

## 4. 两台目标设备的 INF 匹配证据

### Magic Mouse 2 — A1657

`MagicMouse.inf` 中明确包含：

- Bluetooth Classic：`BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&0269`
- USB：`USB\Vid_05ac&Pid_0269&MI_01`
- Driver package display name：`Magic Mouse multi-touch`
- Driver service：`MagicMouse`
- Service binary：`%12%\MagicMouse.sys`
- DriverVer：`11/05/2024, 3.1.5.3`
- `LowerFilters`：`MagicMouse`

### Magic Keyboard 第一代 — A1644

`MagicKeyboard.inf` 中明确包含：

- Bluetooth Classic：`BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&0267`
- USB：`USB\VID_05AC&PID_0267&MI_01`
- 设备说明：`Magic Keyboard 2015`
- Driver service：`MagicKeyboard`
- Service binary：`%12%\MagicKeyboard.sys`
- DriverVer：`11/05/2024, 3.1.5.3`
- `LowerFilters`：`MagicKeyboard`

**因此，官方安装包不是“只支持新款 Apple 设备”：它的 INF 确实为 A1657 和 A1644 这两个 2015/2016 世代设备写了明确匹配项。**

## 5. 驱动安装方式与签名

三个驱动包的 INF 都声明：

- `Class=HIDClass`
- `ServiceType=KernelDriver`
- `StartType=DemandStart`（值 3）
- `PnpLockDown=1`
- 通过设备实例的 `LowerFilters` 注册过滤驱动，而不是把整个 HID 类的所有设备全局替换。

| 驱动 | 服务名 | 用户态 Raw PDO 字符串证据 |
|---|---|---|
| Magic Mouse | `MagicMouse` | `{7D55502A-2C87-441F-9993-0761990E0C7A}\MagicMouseRawPdo` |
| Magic Keyboard | `MagicKeyboard` | `{B28812FC-53E1-4035-9EE6-190ED0EF6025}\MagicKeyboardRaePdo` |
| Magic Trackpad | `MagicTrackpad` | `{97915905-B144-4DCC-B725-A0298481D869}\MagicTrackpadRawPdo` |

以上 Raw PDO / 设备接口名称来自驱动二进制的可见字符串；这只能证明驱动包含相应标识，不能据此推断其完整 IOCTL 协议。

### Microsoft CAT 签名

六份 CAT（x64 与 ARM64 的 Keyboard / Mouse / Trackpad）均为 PKCS#7 SignedData，签名验证成功。签名叶证书主体：

`Microsoft Windows Hardware Compatibility Publisher`

签发者：

`Microsoft Windows Third Party Component CA 2014`

证书链中包含：

`Microsoft Root Certificate Authority 2010`

CAT 中存在 Microsoft 时间戳签名数据，时间戳为 2024-11-05 UTC；签名者证书在签署时处于有效期内。驱动包采用 Microsoft 硬件兼容性发布签名，不是自签名测试驱动。

## 6. 驱动文件清单与 SHA-256

下列是从安装包文件数据区解出的实际文件。这里仅记录元数据和哈希，不把厂商二进制复制进 Magic Control 仓库。

| 包 | 文件 | 字节数 | SHA-256 |
|---|---|---:|---|
| Keyboard x64 | MagicKeyboard.inf | 15,562 | `df7e69958665aa3a890e3ebbaf2d690c35636c25cd5400770d9f80c2cb5341b5` |
| Keyboard x64 | MagicKeyboard.cat | 17,043 | `076b4d743ae565ac8843a7f0f6c913d047fcf417a886de33a7755d6c503ef088` |
| Keyboard x64 | MagicKeyboard.sys | 5,666,712 | `7de587c129eb3ae554cd4b2a35317b35e39036f4bbe51075aa8028e94064ffe8` |
| Mouse x64 | MagicMouse.inf | 5,151 | `0c396ee99e7510c966f27826f426cd9656154192ce40e65a5cdd05d7e07d201f` |
| Mouse x64 | MagicMouse.cat | 13,112 | `f8ec3924036018832fdcfca8412abd5016f7df9b24e32ebf389b955c73d0382c` |
| Mouse x64 | MagicMouse.sys | 6,215,248 | `1dc1e1fdb3c197e069b449af8c0e469e750a9278cead79b97d5eb97b17492ec3` |
| Trackpad x64 | MagicTrackpad.inf | 5,421 | `9e74d2b0aa929ad7b0ebc06795a1a306c2025630e5975d42d85961f299b72972` |
| Trackpad x64 | MagicTrackpad.cat | 13,248 | `af214a0c22567d9d718b946446f098c673d8fdd0468b46a7ff4b7c8662352533` |
| Trackpad x64 | MagicTrackpad.sys | 6,896,992 | `f092b4f42c4283e594ff8b3ab73854ccf5aa5c5fe1b895dfc1884681e47632a1` |
| Keyboard ARM64 | MagicKeyboard.inf | 15,562 | `fdbedff9ae7541de8172de35849e954fb89bde5dadf950a42c301511d74c840f` |
| Keyboard ARM64 | MagicKeyboard.cat | 17,046 | `8a8ab0379600b355db33addda2af6ca8a1f2674ecc0cf860f1221d2c6fb06b42` |
| Keyboard ARM64 | MagicKeyboard.sys | 5,674,664 | `968f5a62b50942589459e56030b14aebfe3a520ea435f01d0c30e41a30093ce1` |
| Mouse ARM64 | MagicMouse.inf | 5,151 | `0ac672ce6e7c69627d5019b3cb481297245dd213f9ea28822a42a9ed60dbdbac` |
| Mouse ARM64 | MagicMouse.cat | 13,114 | `51c6d209be49d626d419060aa56e3a225303ca53ba84ad5896b0849969e2d017` |
| Mouse ARM64 | MagicMouse.sys | 6,232,008 | `ddfd08769373ea04a2910b813bc450766e3ea09cfaaad126a20f59ea9bc24bbf` |
| Trackpad ARM64 | MagicTrackpad.inf | 5,421 | `af1f4c15f742686b0f1745ffd9ad12a865b604292d42172b6c92b9d5aa056881` |
| Trackpad ARM64 | MagicTrackpad.cat | 13,250 | `5ae6b2f5e7f86b181351976d7d0fc2e957cafeb827108611b3f4afe4b3195a0b` |
| Trackpad ARM64 | MagicTrackpad.sys | 6,914,264 | `ff6aaf9093969b987d977608b107ed3dd2dac0302cb43cdd4a940b69543abd32` |

## 7. 用户态组件线索

安装包元数据引用了以下用户态组件名称（这是安装脚本/文件索引中的名称证据，不代表每个组件都在所有配置下启动）：

- 设备控制面板：`MagicMouse2Utilities.exe`、`MagicKeyboardUtilities.exe`、`MagicTrackpadUtilities.exe`
- 兼容/旧型号面板：`MagicMouseUtilities.exe`、`WirelessKeyboardUtilities.exe`、`MagicTrackpad1ControlPanel.exe`
- 后台服务：`MagicUtilities_Service.exe`、`MagicUtilities_Console.exe`
- 其他辅助组件：`BattMonSVC.exe`、`BluetoothPairing.exe`、`KBOSD.exe`、`osd.exe`、`DPInst.exe`、`DriverUnInstaller.exe`

驱动二进制可见字符串还引用 `HKLM\Software\MagicUtilities\Driver` 和系统 `MachineGuid`。这是静态字符串证据；本报告不推断其完整授权或用户态通信协议，也不对专有程序做反编译。

## 8. 对 Magic Control 方案的影响

这次取证纠正了之前的判断：

- **已确认存在满足 Secure Boot 方向的现成签名驱动**：Magic Utilities 3.1.6.4 自带 Microsoft WHCP 签名的 HID LowerFilter，明确支持 A1657 / A1644。
- **但这不是可直接复制的开源方案**：驱动、服务、用户态控制程序均属于 Magic Utilities 专有实现。我们不能把它们的 SYS/CAT/EXE 直接打包进 Magic Control，也不能假定它有公开、稳定、可合法调用的接口。
- **独立替代实现的技术路径已明确**：分别开发 Mouse / Keyboard 的 PnP HID LowerFilter 和用户态服务，按设备实例安装 LowerFilters，保留原有 HIDClass/Apple 栈的其余部分；先在离线测试机验证，再在真实 A1657/A1644 上验收。
- **签名路径**：Windows 10/11 新的第三方内核驱动必须经 Microsoft Hardware Dev Center 签名。微软文档要求 Hardware Dev Center 注册及 EV Code Signing Certificate；Attestation signing 可用于 Windows Desktop 测试分发，WHCP/HLK 用于正式兼容性认证。签名后的驱动可保持 Secure Boot，不需要 Test Mode。
- 因此，当前项目剩余的真正外部前置条件是合法的 EV 证书与 Hardware Dev Center 提交账户/权限；没有这个条件，不应把自签名或测试模式驱动当成可交付替代品。

## 9. 当前 Magic Control 真实状态

| 功能 | 当前状态 |
|---|---|
| A1657/A1644 型号识别 | 已有 VID/PID 识别 |
| 普通鼠标系统设置 | 已实现，系统级设置 |
| A1657 原始多指触控采集 | 未实现 |
| A1657 手势引擎 | 未实现 |
| A1644 Fn/媒体键专用处理 | 未实现 |
| A1657/A1644 专用电量读取 | 尚未实现；已有 Linux HID 公开证据可指导后续 GET_REPORT 验证 |
| 自研 Microsoft 签名 LowerFilter | 未实现；需 EV/Hardware Dev Center 路径 |
| 真实设备兼容验收 | 未完成 |

编译成功、INF 取证、协议文档或模拟报告都不能代替真实设备验证。

## 10. Microsoft 驱动签名依据

- Driver signing policy：<https://learn.microsoft.com/en-us/windows-hardware/drivers/install/kernel-mode-code-signing-policy--windows-vista-and-later->
- Driver signing options / Attestation：<https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings>
- EV certificate requirements：<https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/code-signing-reqs>

## 11. 取证边界

- 未在用户电脑运行安装程序。
- 未安装、替换或修改用户现有 Apple 驱动。
- 未将 Magic Utilities 专有 SYS/CAT/EXE/DLL 放入 Magic Control 仓库。
- 未反编译专有驱动或破解其授权/IPC。
- 本报告只记录静态容器结构、INF 配置、文件哈希、PE 架构和 CAT 签名证据。
