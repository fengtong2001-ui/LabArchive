# 实验档案 Windows 版

macOS 版的独立客户端，用 C# + WinUI 3 重写。目标是与 macOS 版功能对齐，但**不是**同一份代码的编译产物：`mac/` 下的 Swift 源码不会在 Windows 上参与构建。

Windows 版走独立版本线（`0.x`），macOS 继续 `1.x`。两者共用同一个 GitHub 仓库和 Release 页面，附件按平台区分：

```
LabArchive-1.0.5.zip               macOS
LabArchive-win-0.1.0-x64.zip       Windows（绿色免安装）
```

## 目录

```
win/
├── version.props                  Windows 版本号（发布脚本和打包都读这里）
├── RELEASENOTES.md                更新公告，按 # 版本号 分节
├── LabArchive.sln                 仅含核心库和核心测试（可在任意系统上构建）
├── src/
│   ├── LabArchive.Core/           可移植逻辑，不引用 WinUI
│   └── LabArchive.App/            WinUI 3 界面，只能在 Windows 上构建
├── tests/LabArchive.Core.Tests/   xUnit 测试，Linux / macOS / Windows 都能跑
├── build/publish.ps1              出绿色 zip
└── artifacts/                     打包输出（已忽略）
```

`LabArchive.App` 不在解决方案里，因为它的目标框架是 `net8.0-windows`，放进解决方案会让非 Windows 机器上的 `dotnet test` 失败。

## 开发

核心逻辑（可在本机验证）：

```sh
dotnet test win/LabArchive.sln
```

Windows 包（需要 Windows，或者在 GitHub Actions 的 `windows-latest` 上跑）：

```powershell
pwsh win/build/publish.ps1
```

推送 `win-v0.1.0` 标签后，`.github/workflows/windows.yml` 会构建 zip 并作为附件挂到该 Release。

## 更新检查

- 版本号取 `win/version.props`，标签用 `win-v<版本>`。
- 公告读同一个仓库里的 `win/RELEASENOTES.md`，按 `# 版本号` 分节；macOS 版读 `mac/Resources/ReleaseNotes.md`，两者互不影响。
- 下载地址按平台拼接：`LabArchive-win-<版本>-x64.zip`；macOS 仍是 `LabArchive-<版本>.zip`。
- 检查更新只访问 `releases/latest` 和仓库原始文件，不调用 GitHub API，也不会自动替换程序。Windows 版本线始终保持 `0.x`，所以不会抢走 macOS 用户看到的 `1.x` 最新版本。

## 迁移对照

| macOS 源文件 | Windows 对应 | 状态 |
| --- | --- | --- |
| `FolderArchive.swift` | `Core/FolderArchive.cs`、`Core/FolderSnapshot.cs` | 已完成（扫描、分组、搜索、目录身份校验） |
| `Preview.swift`（表格与文本部分） | `Core/DelimitedTable.cs`、`Core/DelimitedPreview.cs`、`Core/TextFile.cs`、`Core/TextPreviewReader.cs` | 已完成（保真 CSV 往返、编码校验、截断预览） |
| `Entry` / 文件类型 | `Core/Entry.cs`、`Core/FileTypes.cs` | 已完成 |
| `WorkbookEdit.swift`、`ArchiveFormula.swift`、`SheetStyle.swift`、`XLSXFormulaStorage.swift` | `Core/Workbook*.cs` | 待移植 |
| `OriginalSave.swift` | `Core/OriginalSave.cs` | 待移植（备份 + 原子替换） |
| `ArchiveApp.swift` | `App/` 主窗口 | 骨架 |
| `Preview.swift`（图片/PDF/Office） | `App/` 预览面板 | 待实现 |
| `ArchiveDocumentEdit.swift`、`SheetGrid.swift`、`FormulaPointing.swift` | `App/` 编辑器 | 待实现 |
| `ImageJReceipt.swift`、`ExperimentDestination.swift` | `Core/ImageJ*.cs` | 待移植 |
| `SpecialistFormats.swift`、`NativeRoundTrip.swift` | `Core/` 路由 | 待移植 |
| `UpdateCheck.swift`、`ReleaseNotes.swift` | `Core/UpdateCheck.cs` | 已完成（公告解析、版本比较、按平台拼附件名；界面待接） |
| `qa/*Cases.swift` | `tests/LabArchive.Core.Tests/` | 已移植 CSV、文本编码、扫描相关用例 |

## 已验证 / 未验证

已验证（本机 macOS，`dotnet test`）：核心库的 CSV/TSV 方言、原样字节保留、UTF-8/UTF-16 BOM 校验、截断预览、扫描分组、多词搜索、目录替换检测、自然排序。

未验证：WinUI 界面、Windows 下的文件系统身份（`GetFileInformationByHandle`）、打包脚本的实际产物。这些需要 Windows 机器或 CI 跑一次。
