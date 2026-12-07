# ReskyGenshinWidget · 原神实时便笺

一个无边框、可固定在桌面的 Windows 液态玻璃挂件，读取米游社「实时便笺」数据，集中展示原粹树脂恢复、每日委托、周本减免、探索派遣、洞天宝钱和质变仪状态。项目/程序集名：`ReskyGenshinWidget`。

<p align="center">
  <img src="docs/widget.png" width="300" alt="液态玻璃挂件" />
  <img src="docs/blur.png" width="300" alt="高斯模糊效果" />
  <img src="docs/settings.png" width="300" alt="设置面板" />
  <img src="docs/qr-login.png" width="300" alt="扫码登录" />
</p>

> 截图使用内置演示数据（树脂上限按当前版本的 200 显示），未展示真实账号信息。

## 功能

- **原粹树脂**：270° 圆环显示当前/上限（默认按 200 计算），精确到秒的回满倒计时，按 8 分钟/点估算恢复速度；真实账号以接口返回的 `max_resin` 为准。
- **每日委托**：完成数/总数、剩余次数。
- **周本减免**：本周剩余减免次数。
- **探索派遣**：最多 5 支队伍，逐队显示角色头像、状态和剩余时间；头像直接使用便笺接口返回的 `avatar_side_icon`；完成时显示「待领取」。
- **洞天宝钱 / 质变仪**：当前数量、回满倒计时；质变仪只展示接口返回的剩余天/时/分，不在本地逐秒递减。
- **扫码登录（推荐）**：设置面板打开米游社二维码，用米游社 App 扫码确认后自动换取 Cookie、识别角色并保存，无需手动复制 Cookie。
- **手动 Cookie**：仍保留粘贴 Cookie 的入口，方便国际服或扫码不可用时使用。
- **账号管理**：登录成功后设置页只显示账号信息，不再显示扫码/Cookie 输入；支持一键复制 Cookie 和注销登录。注销会删除本机 Cookie 与角色信息，重新扫码后才能读取真实便笺。
- **自动刷新**：1 / 3 / 5 / 10 / 15 分钟可选；两次请求之间每秒本地倒计时，不反复请求接口。触发 `5003/1034` 风控时会在主界面自动弹出验证码，取消后暂停 30 分钟，避免循环验证加重风控。
- **开机启动**：默认开启。设置中可关闭；通过当前用户 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 注册，写入失败时回退到启动文件夹快捷方式，不需要管理员权限。
- **验证码窗口自适应**：需要安全验证时，主界面会自动打开验证浮层并把窗口放大到 430×760 DIP，保证拼图确认按钮完整可见；完成或取消后自动收回桌面层、恢复原来的紧凑尺寸。
- **单实例**：同一用户会话只允许一个挂件进程；重复启动会激活已有窗口并立即退出第二个进程。
- **组件开关与排序**：设置中可以勾选/取消每个组件（树脂、委托、周本、派遣、宝钱、质变仪），并用 ↑↓ 调整上下顺序；布局和开关会保存，重启后保持。
- **设置面板**：白色圆角面板 + 深色文字，输入框、卡片和按钮都按浅色主题重绘；字段多时可滚动。
- **紧凑卡片布局**：360×408 DIP 的小挂件，树脂、派遣通栏，委托/周本/宝钱/质变仪两列并排；隐藏组件后高度自动收缩，不再占用大片桌面。
- **桌面组件层**：默认贴在桌面底部，不占任务栏、不进入 Alt+Tab，普通应用窗口会盖在它上面；点设置时自动升到前台，关闭设置后回到底层。按住标题栏拖动可移动，松开即固定并记忆位置。
- **液态玻璃背景**：透明宿主 + DWM 逐像素 alpha + XAML 冷暖渐变、柔光高光和玻璃边缘，壁纸会真实透出；设置中可切换“高斯模糊”，调整玻璃基底颜色和背景不透明度，只影响背景，不影响文字与卡片。
- **可读性保护**：玻璃基底色本身带可调 alpha，默认是半透明蓝灰而不是黑色；不额外叠加固定暗色衬底，透明度低时仍能看清壁纸。
- **高 DPI**：按显示器缩放计算窗口物理尺寸，150% 缩放下不会被裁切。
- **演示模式**：未配置 Cookie 时展示一组可倒计时的演示数据，并在界面明确标注。
- **本地加密**：Cookie 使用 Windows DPAPI（当前用户）加密后保存，不上传任何第三方服务器。

## 首次启动与 SmartScreen

发布包是未签名的自包含 exe。从浏览器下载的 ZIP 会带 Windows 的“网络来源”标记（Mark-of-the-Web），解压后直接运行 exe 时 SmartScreen 可能提示“无法识别的应用”。这不是病毒，也不影响程序功能。

推荐做法：

1. 解压后双击 **`启动原神便笺.cmd`**。它会先对程序目录执行 `Unblock-File` 去掉网络标记，再启动 `ReskyGenshinWidget.exe`，之后不会再弹 SmartScreen。
2. 或者在解压前右键 ZIP → 属性 → 勾选“解除锁定” → 确定，再解压。
3. 也可以对已解压目录执行：

   ```powershell
   Get-ChildItem -Path . -Recurse -File | Unblock-File
   ```

要彻底消除“未知发布者”提示，需要购买受信任的代码签名证书（OV/EV）并对 exe 签名、积累 SmartScreen 信誉；本项目没有签名证书，因此不伪造签名，也不建议关闭系统 SmartScreen。

## 安装版与便携版

发布目录提供两种形式：

| 版本 | 文件 | 特点 |
| --- | --- | --- |
| 安装版 | `ReskyGenshinWidget-Setup-1.0.0.exe` | 安装到 `%LOCALAPPDATA%\Programs\ReskyGenshinWidget`，创建开始菜单/可选桌面快捷方式，写入标准卸载项，可在“设置 → 应用”中卸载 |
| 便携版 | `ReskyGenshinWidget-Portable-1.0.0.zip` | 解压即用，带 `portable.mode` 标记；数据在程序目录 `data`，默认不写开机启动、不写注册表 |

安装版和便携版共用同一套程序与扫码登录。便携版放在 U 盘或任意可写目录即可运行；安装版适合固定使用。

## 环境要求

| 项目 | 要求 |
| --- | --- |
| 系统 | Windows 10 1809+ / Windows 11，x64 |
| 构建 | .NET 8 SDK |
| 运行 | .NET 8 Desktop Runtime；Windows App SDK 已随程序自包含 |
| 开发工具 | 可选 Visual Studio 2022，安装「Windows 应用开发」工作负载 |

项目使用 **Windows App SDK 1.8 LTS**（`1.8.260921001`）和 **Windows SDK BuildTools 10.0.26100.9457**，目标框架 `net8.0-windows10.0.19041.0`，`WindowsPackageType=None`，即非打包（unpackaged）WinUI 3 应用。二维码由 **QRCoder 1.6.0** 生成。

## 构建与运行

在仓库根目录执行：

```powershell
dotnet build .\ReskyGenshinWidget.csproj -p:Platform=x64
```

构建产物：

```text
bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\ReskyGenshinWidget.exe
```

直接运行：

```powershell
.\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\ReskyGenshinWidget.exe
```

发布为自包含目录（目标机器无需安装 .NET）：

```powershell
dotnet publish .\ReskyGenshinWidget.csproj `
  -c Release -p:Platform=x64 -r win-x64 `
  --self-contained true -p:PublishSingleFile=false `
  -o .\dist\ReskyGenshinWidget-win-x64
```

发布后运行 `dist\ReskyGenshinWidget-win-x64\ReskyGenshinWidget.exe`。

> **WinUI 3 发布注意**：`dotnet publish` 可能不会自动带上应用的 `ReskyGenshinWidget.pri`、`App.xbf`、`MainWindow.xbf`、`Controls\ResinRing.xbf`。若发布版启动即退出，并报 `XamlParseException: XAML parsing failed`，从 `bin\x64\Release\net8.0-windows10.0.19041.0\win-x64` 把这些文件按相同相对路径复制到发布目录即可。GitHub Actions 已自动处理这一步。

生成安装版（需要 Inno Setup 6，发布目录需已经在 `dist\ReskyGenshinWidget-win-x64`）：

```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" `
  /DMyAppVersion=1.0.0 `
  .\installer\ReskyGenshinWidget.iss
```

生成便携版：在发布目录中放一个空的 `portable.mode`，再把目录压缩为 ZIP。便携版不会默认写开机启动，数据保存在程序目录 `data`。

### GitHub Actions 自动构建

仓库内置 [`.github/workflows/build.yml`](.github/workflows/build.yml)，在 `windows-latest` 上自动完成：

1. `dotnet publish` 自包含 win-x64；
2. 补齐 `.pri` / `.xbf`；
3. 安装 Inno Setup 并编译安装包；
4. 生成带 `portable.mode` 的便携包；
5. 生成 SHA-256 校验文件；
6. 直接把安装包、便携包、校验文件作为**独立 Release 资产**上传，不再把多个包合进一个 Artifacts 压缩包。

触发方式：

- 手动：Actions → `Build installer and portable` → Run workflow，可填版本号（默认 `1.0.0`）。
- 推送标签：`git tag v1.0.0 && git push origin v1.0.0`。
- 推送到 `main` / `master`：自动创建/更新 `v<version>-build.<run_number>` Release。
- Pull Request：只构建验证，不发布 Release。

Release 中三个资产分别独立：

```text
ReskyGenshinWidget-Setup-<version>.exe
ReskyGenshinWidget-Portable-<version>.zip
SHA256SUMS.txt
```

安装包是单个 `.exe`，便携包本身必须是 `.zip`（解压即用）；两者不会再次被合并成一个压缩包。


> 本仓库开发机上使用了工作区内的本地 .NET 8 SDK（`.dotnet`）；普通开发机安装 .NET 8 SDK 后直接使用上面的命令即可。

## 外观与桌面固定

- 默认外观是**液态玻璃**：深色透明玻璃底、青色/紫色柔光、金色边缘高光，窗口无系统边框，启动后出现在当前屏幕右上角并贴在桌面底部。窗口为 360×408 DIP 的紧凑卡片尺寸，组件可单独隐藏。
- 设置 → **背景效果** 可切换：
  - **液态玻璃**：只开启逐像素透明，壁纸清晰可见，玻璃层负责冷暖渐变与柔光。
  - **高斯模糊**：把整个客户区作为 DWM blur region，适合浅色壁纸；实际模糊强度由 Windows 透明效果和显卡决定，部分 Windows 11 机器上只表现为轻微柔化。
- **玻璃基底颜色**：点设置中的颜色块用取色器调整，支持 alpha（透明度）和十六进制输入（`#AARRGGBB`）。默认是半透明的深蓝灰 `#B314243A`，不是黑色；想要更透可以降低 alpha 或把背景不透明度拉低。
- **背景不透明度** 10%–92% 实时预览；只作用于背景玻璃层，文字、卡片和图表保持清晰。
- **常驻桌面**：窗口固定在桌面层，不占任务栏，也没有“置顶/贴桌面”开关；按 Win+D 显示桌面后仍会保留，进程关闭前一直显示。打开设置或扫码浮层时会临时到前台，关闭后自动回到底层。
- 设置页的修改是实时预览：点「保存并使用」持久化，点「取消」恢复打开设置前的效果。

## 扫码登录（推荐）

1. 打开挂件 → 右上角齿轮 → **扫码登录米游社（推荐）**。
2. 用米游社 App 扫描窗口里的二维码（App 内「我的 → 右上角扫一扫」）。
3. 在手机上确认登录。
4. 程序自动完成：换取 `ltoken_v2` / `cookie_token_v2` → 保存加密 Cookie → 调用角色接口识别 UID/区服/昵称 → 关闭设置并刷新便笺。
5. 如果账号下有多个原神角色，默认取第一个；可在设置中手动改 UID 和区服。

二维码约 4 分钟有效；过期后会自动刷新，也可以点「刷新二维码」。创建与轮询复用同一设备 ID，避免触发设备风控。

> 扫码只用于米哈游通行证的官方二维码登录流程，不接触账号密码。轮询在关闭浮层或登录完成后立即停止。

## 手动配置 Cookie（备用）

1. 在浏览器登录米游社通行证（国服 `https://user.mihoyo.com/`，国际服 `https://www.hoyolab.com/`）。
2. 打开开发者工具 → Application/Storage → Cookies，选择 `.mihoyo.com` 或 `.hoyolab.com`。
3. 复制以下字段，拼成一行 `name=value; name=value`：
   - 国服：`ltuid_v2`、`ltoken_v2`、`cookie_token_v2`、`ltmid_v2`（有哪个复制哪个，至少要有用户 ID 和 token）。
   - 国际服：`ltuid_v2`、`ltoken_v2`、`ltmid_v2`。
4. 打开挂件 → 设置 → 粘贴完整 Cookie。
5. UID 可点「自动识别角色」自动填入；识别失败时手动填写游戏 UID，并选择区服。
6. 点「测试连接」确认能读到树脂，再点「保存并使用」。扫码登录成功后 Cookie 输入框会显示「已保存 Cookie，留空保持不变」。

> Cookie 等同于登录凭证。请只使用自己的账号，不要把 Cookie 发给别人，也不要粘贴到不可信的网站。

## 数据与安全

- 设置文件优先保存到程序目录下的 `data\settings.json`（便携模式，重装/移动目录时配置跟随程序）。程序目录不可写时回退到 `%LOCALAPPDATA%\ReskyGenshinWidget\settings.json`，再不行回退到 `%TEMP%\ReskyGenshinWidget\settings.json`。
- Cookie 使用 `ProtectedData.Protect(..., DataProtectionScope.CurrentUser)` 加密，密文以 Base64 保存；同一台机器的其他 Windows 用户无法解密。
- UID、区服、刷新间隔、桌面模式、背景效果（液态玻璃/高斯模糊）、背景不透明度、玻璃基底颜色、组件顺序/隐藏列表、窗口坐标以明文保存在同一设置文件中。
- 程序只直接请求米哈游/HoYoverse 的 HTTPS 接口，没有遥测、统计或第三方上传。
- 如需清除凭据：在设置中覆盖保存新 Cookie，或退出程序后删除上述 `settings.json`。

## 项目结构

```text
ReskyGenshinWidget/
├─ App.xaml / App.xaml.cs          应用入口与主题资源
├─ MainWindow.xaml / .xaml.cs      挂件界面、窗口行为、设置与扫码交互
├─ Assets/App.ico                  应用图标
├─ Controls/
│  └─ ResinRing.xaml / .xaml.cs    270° 树脂圆环控件
├─ Converters/
│  └─ BoolToVisibilityConverter.cs
├─ Models/
│  ├─ DailyNote.cs                 便笺接口模型
│  ├─ GameRole.cs                  角色列表模型
│  ├─ ServerCatalog.cs             UID→区服映射
│  └─ WidgetSettings.cs            本地设置
├─ Services/
│  ├─ GenshinApiClient.cs          实时便笺/角色列表、DS 签名、Cookie 规范化
│  ├─ MiHoYoQrLoginService.cs      米游社扫码登录、轮询、换票
│  ├─ QrCodeRenderer.cs            二维码 PNG → BitmapImage
│  ├─ SettingsStore.cs             DPAPI 加密与设置读写
│  └─ TimeUtil.cs                  倒计时格式化
├─ ViewModels/
│  ├─ ObservableObject.cs
│  ├─ ExpeditionItem.cs
│  └─ WidgetViewModel.cs           页面状态、倒计时、演示数据
└─ docs/                           界面截图
```

## 实现说明

> 扫码登录与角色接口的协议细节参考了开源项目 [BTMuli/TeyvatGuide](https://github.com/BTMuli/TeyvatGuide)，在此致谢。

- **扫码协议**：`POST https://passport-api.mihoyo.com/account/ma-cn-passport/app/createQRLogin` 创建二维码；`.../queryQRLoginStatus` 轮询 `Init/Created/Scanned/Confirmed`；确认后用 `.../ma-cn-session/app/exchange` 分别换 `ltoken_v2`（dst_token_type=2）和 `cookie_token_v2`（dst_token_type=4）。请求按米游社 App 2.119.0 的 DS 规则签名。
- **角色识别**：优先用扫码得到的 stoken 调 `https://api-takumi.miyoushe.com/binding/api/getUserGameRolesByStoken`（K2 仅签名、client_type=2），失败再回退普通 Cookie 角色接口；解析 `game_uid`/`uid` 两种字段。
- **设备指纹**：启动时调用 `POST https://public-data-api.mihoyo.com/device-fp/api/getFp`，用本地稳定 `device_id`、seed 和 Android 设备信息换取服务器签发的 `device_fp`，缓存到 `data/device.json`；所有记录接口都带这个真实 `x-rpc-device_fp`。取不到时回退 10 位数字，不再使用全 0 的占位指纹。
- **便笺接口**：国服 `https://api-takumi-record.mihoyo.com/game_record/app/genshin/api/dailyNote`，国际服 `https://sg-public-api.hoyolab.com/event/game_record/genshin/api/dailyNote`（旧端点回退）。请求带 `server`、`role_id`，按服生成 `DS` 签名和对应客户端请求头。
- **倒计时**：接口返回的 `resin_recovery_time`、`remained_time`、`home_coin_recovery_time` 作为基准，`DispatcherQueueTimer` 每秒本地递减；到达刷新间隔后重新请求。
- **窗口**：`OverlappedPresenter.SetBorderAndTitleBar(false,false)` 去掉系统边框；标题栏按住左键后由 16ms 定时器读取屏幕光标位置移动 `AppWindow`，松开保存位置；桌面模式用 `HWND_BOTTOM` + `WS_EX_NOACTIVATE` 贴底，打开设置时临时升到前台。
- **透明背景**：自定义 `SystemBackdrop` 提供全透明合成刷，`DwmEnableBlurBehindWindow` 的空 region 打开逐像素 alpha，`WM_ERASEBKGND` 重绘为透明黑；XAML 玻璃层负责柔光、边缘高光，玻璃基底颜色与透明度由 `GlassTint` + `BackdropOpacity` 实时合成。
- **DPI**：`AppWindow.Resize` 使用物理像素，窗口尺寸按 `GetDpiForWindow(hwnd)/96` 缩放；位置会夹取到当前显示器工作区，避免换屏后跑出屏幕。
- **演示数据**：未配置 Cookie 或首次启动时加载，倒计时照常运行，便于先看界面；演示树脂为 126/200。

## 已知限制

- 非打包应用，没有 MSIX 安装包；直接运行 exe 即可。
- 当前只支持单个账号，不支持多账号切换。
- 关闭窗口即退出，没有托盘/开机自启；退出后计时停止。
- 实时便笺是非官方接口，米游社可能调整签名、风控或字段；若出现 `10001`、`-1`、`1034` 等错误，通常需要重新登录并更新 Cookie。
- 国际服接口在部分网络环境下可能不可达，需要自行保证网络连通。
- 仅支持原神，不包含崩坏：星穹铁道等其它游戏。
- 开发环境实测中，测试账号的扫码登录、角色识别、真实便笺均已成功；便笺返回真实的树脂、委托、派遣、洞天宝钱和质变仪数据。若仍出现 `5003`，优先检查 `data/device.json` 是否拿到了服务器指纹，并等待 30–60 分钟再试。

## 常见问题

**一直显示「演示模式」**  
说明还没有保存有效 Cookie。打开设置扫码登录或粘贴 Cookie，保存后会切换为真实数据。

**提示登录失效 / retcode 10001**  
Cookie 过期或不完整。重新扫码登录，或重新复制新的 `ltuid_v2`、`ltoken_v2`、`cookie_token_v2` 后再保存。

**提示「米游社触发了安全验证（5003）」**  
最常见原因是 `x-rpc-device_fp` 缺失或使用了全 0 占位值。程序启动时会先从 public-data-api 获取服务器指纹并缓存到 `data/device.json`；可打开该文件确认 `fp` 是 12–16 位十六进制，而不是 10 位数字兜底。确认后仍出现 5003，先停止反复刷新，等待 30–60 分钟；若仍不行，建议等待 24 小时或更换网络出口再试。

**自动识别角色失败**  
先确认扫码登录已完成；仍失败时手动填写 UID 并选择区服。便笺接口本身不依赖角色列表。

**窗口在 150% 缩放下被裁切**  
请使用当前版本；窗口尺寸已按 DPI 缩放。若仍异常，删除设置文件中的窗口坐标后重启。

**找不到设置文件**  
先看 exe 同级的 `data\settings.json`；若目录不可写，程序会回退到 `%LOCALAPPDATA%\ReskyGenshinWidget\settings.json` 或 `%TEMP%\ReskyGenshinWidget\settings.json`。

**想重置所有设置**  
退出程序，删除上述 `settings.json`，重新启动。
