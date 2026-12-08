# 实验档案

macOS 上的实验档案浏览工具。按电脑上已有的文件夹结构分组、搜索和预览实验文件；表格和文本可以内嵌编辑，另存副本，或在备份后回写原文件。应用不会移动、上传或重命名原文件。

## 安装

到 [Releases](https://github.com/fengtong2001-ui/LabArchive/releases) 下载最新的 `LabArchive-x.y.z.zip`，解压后把「实验档案」拖进「应用程序」。

- 当前提供 Apple 芯片（arm64）的构建，需要 macOS 13 或以上。
- 应用没有经过 Apple 公证。第一次打开若提示无法验证开发者，请在访达中右键点击应用，选择「打开」。
- Windows 版正在开发中（0.x 版本线），下载和更新会放在同一个 Releases 页面；源码、构建方法与当前进度见 [win/README.md](win/README.md)。

## 检查更新

- 启动时每天最多检查一次 GitHub Releases；菜单「实验档案 → 检查更新…」可随时手动检查。
- 发现新版本时显示该版本的更新说明，点「下载新版本」在浏览器中下载安装包。
- 「实验档案 → 启动时自动检查更新」可以关闭自动检查。
- 升级后第一次打开会弹出本版本的更新公告。

## 从源码构建

需要 macOS 和 Xcode 命令行工具（`xcode-select --install`）。

```sh
python3 qa/build-mac-candidate.py --output "$HOME/Downloads/实验档案-构建.app"
codesign --verify --strict "$HOME/Downloads/实验档案-构建.app"
```

输出路径必须是尚不存在的 `.app`，脚本不会覆盖已有应用。自检命令和源码说明见 [从这里开始.md](从这里开始.md)。

## 发版

1. 在 `qa/build-mac-candidate.py` 中更新 `CFBundleShortVersionString` 和 `CFBundleVersion`。
2. 在 `mac/Resources/ReleaseNotes.md` 顶部加入新版本段落（`# 版本号`）。构建脚本会检查这一段是否存在。
3. 构建并签名后打包成 zip，附件名必须是 `LabArchive-版本号.zip`。创建 GitHub Release，tag 为 `v版本号`，并把 zip 作为附件上传。
   - 应用通过「最新版本」页面（`releases/latest`）查找新版本，不调用 GitHub API，所以 Release 必须是正式版（不能是草稿或预发布）。
   - 更新公告取自该 tag 下的 `mac/Resources/ReleaseNotes.md`，所以 tag 指向的提交必须包含该版本的公告段落。
