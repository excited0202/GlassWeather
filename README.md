# GlassWeather · 一片天气

**让任务栏只多一个温度，把细节留给点开的那一刻。**

GlassWeather 是一个 Windows 通知区天气小工具。平时只显示带单位的气温，不占桌面；轻点温度，一张随背景变色的玻璃卡片在任务栏旁展开。当天高低温、逐小时气温曲线和接下来几小时的降雨概率，都在这一张卡片里。

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/glass-still.png">
  <img src="docs/glass-in-motion.webp" width="736" alt="固定的天气卡后方，青紫色光带与暖色圆盘缓缓移动；沿着光带看，可以对照玻璃内外的颜色和边缘折射。">
</picture>

**顺着那根细金线看：** 卡片外是原来的底色，进入玻璃后颜色变柔，穿过边缘时会有一小段错位。[查看静帧](docs/glass-still.png)

<img src="docs/edge-study.png" width="736" alt="同一帧右上角的两倍放大对照：左侧只有背景，右侧叠上玻璃，可对照暖色圆盘边缘、细线和卡片圆角。">

左边是裸背景，右边是盖上卡片后的同一位置，均放大两倍。两张演示都使用 v0.1.0 的材质和界面代码、固定预报和合成背景逐帧离屏渲染；没有后期添加反光或模糊，也不是桌面录屏。[制作说明](tools/showcase/README.md)

### 少带一个运行时，多用一点系统能力

- **一个小程序。** 通知区图标使用 Windows Forms，卡片和文字由 WPF 绘制，背景取样交给 Win32/GDI。程序不内嵌浏览器，不依赖 WebView2、Electron 或第三方 NuGet 包。已验证版本的 EXE 约 79 KiB，不含系统已有的 .NET Framework。
- **玻璃要透光，天气要读得清。** 背后的桌面直接透过卡片；程序对边缘附近的窄条取色，近似折射与散射。左上角只留一条细反光；背后是密集文字时，气温和图表会获得更多衬色。这是受 Liquid Glass 启发的 Windows 实现，不是 Apple 的原生材质。
- **动效跟手，也懂得停下。** 展开和收起可以中途反向，不必等上一段动画结束；收起后停止背景取样。气象数据的刷新与玻璃的实时响应彼此独立。

### 构建与使用

已在 Windows 11 x64 验证。需要系统提供的 **.NET Framework 4.x（含 WPF 和 64 位 C# 编译器）** 以及 Windows PowerShell。无需安装 Visual Studio 或还原包。在源码目录运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
.\GlassWeather.exe
```

脚本在临时目录编译，将单个 `GlassWeather.exe` 放回源码目录。`-ExecutionPolicy` 只作用于这次 PowerShell 进程。

点击通知区的温度打开或收起；按 **Esc** 也能收起。右键可刷新或退出。如果 Windows 把图标放进了 **∧**，可在「设置 → 个性化 → 任务栏」里调整通知区显示。程序本身不会注册开机启动。

### 数据与隐私

首版内置**厦门市思明区，北京时间**。使用区域中心坐标，不请求设备定位，也没有城市选择器。要换成其他中国城市，可修改 `GlassWeather.cs` 中的预报坐标和地区文案，以及 `Weather.xaml` 中的标题和地点，再重新编译。若改用其他时区，还要同步修改请求时区、使用 UTC+8 的日期判断和时间提示。

天气来自 [Open-Meteo](https://open-meteo.com/)，启动时请求，此后每 **15 分钟**请求一次；卡片显示数据时间，而不是承诺每次请求都会产生新预报。「打开系统天气」是独立入口，**不是数据来源**。最近一次预报保存在 `%LOCALAPPDATA%\SimingGlassWeather\forecast.json`。玻璃取样仅在本机内存中处理，不保存或上传桌面图像。

天气数据及公共 API 的使用遵循 [Open-Meteo 条款](https://open-meteo.com/en/terms)，与本项目的源码许可证分开。MiSans 是可选的本机字体，不随仓库分发；未安装时使用系统字体。

### 源码与许可

`Weather.xaml` 定义布局，`LiveBackdrop.cs` 处理材质，`CardMotion.cs` 控制开合动效，`GlassWeather.cs` 连接托盘和预报。源码使用 [MIT License](LICENSE)。弹簧动画参考 Popmotion，并保留了 [Popmotion / Wobble 的许可和署名](Motion-LICENSE.txt)。
