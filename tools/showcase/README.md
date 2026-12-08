# 首页材质演示

输入是 v0.1.0 便携包中的 `GlassWeather.exe`，不是重新设计的卡片。演示程序绘制一张可移动的合成壁纸，再调用发布版的布局、预报绘制、玻璃材质和 WPF 渲染路径。它为离屏取样入口提供卡片周围的背景色条，将输出的透明界面叠回同一帧。没有访问用户桌面或在线预报。

| 输出 | 内容 |
| --- | --- |
| `docs/glass-in-motion.webp` | 736 × 498，64 帧 × 70 毫秒，无损循环；用于演示外观，不用于衡量实时性能 |
| `docs/glass-still.png` | 动图第 1 帧，亦用于减少动态效果的显示偏好 |
| `docs/edge-study.png` | 相同画面坐标的裸背景 / 叠加卡片对照，按 2 倍最近邻放大，无锐化 |

### 重现

在 Windows PowerShell 中，把 v0.1.0 便携包解压到独立的临时工作目录。将以下 `$source` 指向仓库的 `tools\showcase`，在该工作目录中运行。Python 和 Pillow 只用于将帧封装成动图，不是天气程序的依赖。

```powershell
$source = 'C:\path\to\GlassWeather\tools\showcase'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = 'WindowsBase','PresentationCore','PresentationFramework' | ForEach-Object {
    '/r:' + (Join-Path $fx "WPF\$_.dll")
}
& "$fx\csc.exe" /nologo /optimize+ /codepage:65001 @refs /r:GlassWeather.exe /r:System.Drawing.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /out:Showcase.exe "$source\Showcase.cs"
.\Showcase.exe frames
python "$source\encode.py" frames glass-in-motion.webp
```

`frames\f000.png` 是静帧，`frames\edge.png` 是局部对照。编码脚本逐帧解码核对像素，确保编码没有额外改变文字、色带或玻璃轮廓。
