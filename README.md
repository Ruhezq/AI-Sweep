<p align="center">
  <img src="docs/logo.png" width="120" alt="AI Sweep">
</p>

# AI Sweep 0.3.0 · hyper

专门清理 **AI 留下的垃圾**的 Windows 小工具。单文件 1.22 MB，双击即用。

定位很明确：主角是 AI 垃圾，系统垃圾只是顺手带走。

## 这一版改了什么

| 项目 | 0.2.0 | 0.3.0（此版） |
| --- | --- | --- |
| 定位 | 通用磁盘清理 | **AI 垃圾专项**，系统垃圾降为附带 |
| 名字 | Sweep | **AI Sweep** |
| 首页 | 全部垃圾混在一起 | 顶部只报 AI 垃圾，非 AI 分组默认收起 |
| 隔离区 | 默认落 C 盘 | **默认自动选剩余空间最大的非系统盘**，可自定义，可一键恢复自动 |
| 重复项 | 同一份数据被两个路径指到会算两次 | 按物理身份（卷序列号 + 文件 ID）去重 |
| 图标 | 临时图形 | 星光垃圾桶，10 个尺寸 ico（16→256） |
| 删除结果 | 只看有没有报错 | 删完回头核对文件是否真没了；没删掉就如实报失败，不再谎报成功 |
| 体积 | 1.02 MB | 1.22 MB |

## 直接运行

```
release\AI-Sweep-0.3.0-hyper.exe
```

不想 clone 代码的话，直接下最新发行版：[**AI Sweep 0.3.0**](https://github.com/Ruhezq/AI-Sweep/releases/latest)。

只发一个 exe。界面用系统自带的 WebView2 运行时（Windows 11 自带）。

## AI 专项扫什么

- **AI 会话中间文件**：助手干活时写的草稿、脚本、临时图片。按会话列出来，只删每个会话的 `temp` 子目录，聊天记录和成品不动。最近 2 小时内改动过的会话自动跳过，正在用的不碰。
- **AI 会话产出物**：AI 生成的成品文件，默认不勾选，超过 30 天才列。
- **AI 模型缓存**：模型下载缓存、推理临时数据。
- **AI 生成物 / 图片 / 编码轨迹**：散落在各处的 AI 产出，路径里带 `assets`、`skills`、`src`、`lib`、`docs` 这类技能与源码资产的一律不碰。
- **AI 项目的安装包与构建产物**：`build`、`dist`、`release`、`我的APK` 等目录里的 apk / exe / zip 堆积，同一目录只留最新 1 个。

非 AI 的部分（系统临时文件、缓存、日志、其他大件）照扫照列，但默认收起、排在后面，用灰色标出来，不抢主位。

## 隔离区

- 默认位置：**自动选剩余空间最大的非系统盘**（`X:\AISweep-Quarantine`），不再占 C 盘。
- 设置页顶部有「隔离区位置」卡片，显示当前路径、所在盘剩余空间、已占用大小。
- 「更改位置」可自选目录；「恢复自动选」一键回到自动模式。
- 选到系统盘、盘符根、`Windows`、`Program Files`、`$Recycle.Bin`、`System Volume Information` 这类地方会被拒绝并说明原因。

## 安全护栏

- 系统目录、盘符根、`Recovery`、`Boot`、`EFI`、`$Windows.~BT`、系统关键可执行文件（`cmd.exe`、`powershell.exe`、`explorer.exe`、`lsass.exe` 等）严禁误删。
- 普通清理默认进隔离区，可原样还原。
- 「直接删除」不进隔离区，必须二次确认。
- 回收站单独处理，清空不可恢复。

## 配置

```
%APPDATA%\AISweep\config.json
```

WebView2 数据、原生 Loader、崩溃日志都在 `%LOCALAPPDATA%\AISweep\`。

## 构建

```
.\build.ps1              # 编译出 out\Sweep.exe
.\build.ps1 -SelfTest    # 连同自检一起跑
.\build.ps1 -Run         # 编译后直接启动界面
```

编译完成后脚本会自动把产物复制到 `release\` 并改成发布名。

- 用 .NET Framework 4.8 自带 `csc.exe` 编译，不需要 dotnet SDK。
- 界面资源（HTML / CSS / JS）内联进 exe。
- WebView2 托管 DLL 作为资源嵌入，原生 Loader 首次运行释放到 `%LOCALAPPDATA%\AISweep\bin`。
- `build.ps1` 必须保存为 UTF-8 带 BOM，否则 PowerShell 5.1 会把中文字符串按 GBK 解析。

自检覆盖：规则命中、安全护栏、隔离还原往返、大小统计、去重、配置读写，共 34 项，全在临时沙箱里跑，不碰真实文件。

## 隔离区以外的行为提醒

- 扫描全程只读，扫描不会移动或删除任何文件。
- 清理动作只在用户点了按钮、并且勾选了具体项之后才执行。

## 赞赏

如果这个小工具帮你清出了空间，可以请作者喝杯水。完全自愿，不给也照用不误。

软件里也留了入口：设置页 →「支持作者」→ 点「赞赏作者」，会弹出同一组二维码，不用回来看 README。

<p>
  <img src="docs/donate/wechat.png" width="240" alt="微信支付">
  &nbsp;&nbsp;
  <img src="docs/donate/alipay.png" width="240" alt="支付宝">
</p>

## 许可

MIT License，见 [LICENSE](LICENSE)。