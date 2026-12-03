# 声匣 · 网易云音乐格式转换器

把一个或多个 `.ncm` 下载文件或完整的旧版 `.uc` 缓存拖进窗口，点 **开始转换**。默认的 **原格式提取** 会保留原来的音频数据。如果文件里装的是 FLAC，打开输出目录就能找到同名的 `.flac` 文件。

**[下载 Windows 版 · SoundBox-v1.0.0-Windows.zip](https://github.com/wantieacid/wantie_SoundBox/releases/download/v1.0.0/SoundBox-v1.0.0-Windows.zip)**

1. 解压 ZIP，双击 **干柠檬的音乐收费.exe**，打开「声匣」。
2. 拖入文件，在右侧选择 **输出格式**。想把音频送进剪辑软件时，可以选 **WAV · 24 位 PCM**。
3. 点 **开始转换**。完成后点 **打开目录** 找到文件，默认位置是 Windows「音乐」文件夹下的「声匣导出」。同名文件会自动加编号。

## 格式和依赖

支持原格式提取，以及 FLAC、MP3、WAV、ALAC、AAC、Opus 输出。原格式提取由程序直接完成。需要重新编码时，请先将 [FFmpeg](https://ffmpeg.org/download.html) 加入 PATH，或将 `ffmpeg.exe` 和所需 DLL 放到程序旁边。

程序面向 Windows 和 .NET Framework 4.8。本次发布在 Windows 11、.NET Framework 4.8.1 和 FFmpeg `N-121616-ga2914a1ec3` 环境下，以合成的旧版 UC 样本验证了全部七个输出选项。原格式提取导出的 FLAC 与测试音源的 SHA-256 一致。

完整的格式说明、码率、元数据处理与源码构建步骤见[使用说明](使用说明.md)。

## 第三方项目

NCM 解析参考 [taurusxin/ncmdump](https://github.com/taurusxin/ncmdump/tree/4ede4cee1bad35bbf28a7b5524feeca0422a4feb)，随附其 [MIT 许可](licenses/ncmdump-MIT.txt)。旧版 UC 格式参考和 FFmpeg 项目地址收录在使用说明中。

## 作者与反馈

作者：完铁（wantie）。遇到转换问题，可以在 [GitHub Issues](https://github.com/wantieacid/wantie_SoundBox/issues) 留下输入扩展名、所选输出格式和失败提示。也可以通过微信 `WanTieAcid` 或邮箱 [2476797695@qq.com](mailto:2476797695@qq.com) 联系。

## 自愿赞助

| 支付宝收款码 | 微信支付收款码 |
| :---: | :---: |
| <img src="docs/sponsor/alipay.jpg" alt="支付宝收款码" width="240"> | <img src="docs/sponsor/wechat-pay.jpg" alt="微信支付收款码" width="240"> |
