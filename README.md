# Plain Craft Launcher

[![Stars](https://img.shields.io/github/stars/Meloong-Git/PCL?style=flat&logo=data:image/svg%2bxml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZlcnNpb249IjEiIHdpZHRoPSIxNiIgaGVpZ2h0PSIxNiI+PHBhdGggZD0iTTggLjI1YS43NS43NSAwIDAgMSAuNjczLjQxOGwxLjg4MiAzLjgxNSA0LjIxLjYxMmEuNzUuNzUgMCAwIDEgLjQxNiAxLjI3OWwtMy4wNDYgMi45Ny43MTkgNC4xOTJhLjc1MS43NTEgMCAwIDEtMS4wODguNzkxTDggMTIuMzQ3bC0zLjc2NiAxLjk4YS43NS43NSAwIDAgMS0xLjA4OC0uNzlsLjcyLTQuMTk0TC44MTggNi4zNzRhLjc1Ljc1IDAgMCAxIC40MTYtMS4yOGw0LjIxLS42MTFMNy4zMjcuNjY4QS43NS43NSAwIDAgMSA4IC4yNVoiIGZpbGw9IiNlYWM1NGYiLz48L3N2Zz4=&logoSize=auto&label=Stars&labelColor=444444&color=eac54f)](https://github.com/Meloong-Git/PCL/)
[![Issues](https://img.shields.io/github/issues/Meloong-Git/PCL?style=flat&label=Issues&labelColor=444444&color=1F883D)](https://github.com/Meloong-Git/PCL/issues)
[![哔哩哔哩](https://img.shields.io/badge/动态-BiliBili-00A4DB?style=flat&labelColor=444444&logoSize=auto)](https://space.bilibili.com/11343203/dynamic)
[![爱发电](https://img.shields.io/badge/赞助-爱发电-946ce6?style=flat&labelColor=444444&logoSize=auto)](https://meloong.com/afd/a/LTCat)

包含 PCL 的大部分源代码，包括 UI 库、动画模块、下载模块、Minecraft 启动模块等！<br/>
代码并不是实时更新的，它会在每次 PCL 发布更新时同步一次。<br/>
非常感谢社区的大力支持！

<br/>

### PM 发行版

启动器从 `mqh9007/PCL` 的 GitHub Releases 检查更新。发现新版本时显示发行日志，由用户确认后下载。启动器校验 GitHub 提供的 SHA-256、文件大小及程序版本，替换后自动重启并显示发行日志。

版本标签格式为 `上游版本号-pm-序号`。同一个上游版本再次发版时，在 `Modules/ModPmUpdate.vb` 增加 `PmRevision`。上游版本变化时序号自动按 1 计算。需要在新版本的基础上继续发版时，把 `RevisionUpstreamVersion` 改成当前上游版本，再将 `PmRevision` 设为该版本的下一序号。

将与程序版本完全一致的标签推送到 fork 后，GitHub Actions 会构建 Debug 和 Release，并将 Release 的 `Plain Craft Launcher 2.exe` 发布到 GitHub Releases，同时提供首次安装用的 ZIP，解压后的程序仍为 `Plain Craft Launcher 2.exe`。GitHub 资产 URL 中的文件名可能以点替换空格，启动器更新时使用原来的文件名。普通分支推送仅构建并上传 Actions 产物。

### 多人游戏默认列表

在 fork 的 **Settings → Secrets and variables → Actions → Variables** 中添加仓库变量 `PCL_DEFAULT_SERVERS`。格式为 `服务器名:地址,服务器名:地址`，也可用换行分隔，地址支持端口和 IPv6。变量会在构建时写入启动器，修改后需重新构建并发布。

在启动器的 **设置 → 启动 → 多人游戏** 可修改列表、切换开关或恢复构建时的默认值。启动游戏时只补入当前实例尚未收藏的地址，已保存的条目及其设置会保留。未配置变量时默认列表为空。

服务器列表读写使用 [fNbt](third-party/fNbt-LICENSE.txt)。

### 相关资源
- [PCL 下载](https://meloong.com/pcl)：下载可免费使用的正式版 PCL！
- [PCL 功能投票](https://github.com/Meloong-Git/PCL/discussions/2)：来参加投票吧，开发者会优先处理票数较高的项目！
- [帮助文档库](https://github.com/LTCatt/PCL2Help)：PCL 内置帮助文档的存储库
