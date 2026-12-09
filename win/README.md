# 实验档案 Windows 版

macOS 版的独立客户端，用 C# + WinUI 3 重写。目标是与 macOS 版功能对齐，但**不是**同一份代码的编译产物：`mac/` 下的 Swift 源码不会在 Windows 上参与构建。

Windows 版走独立版本线（`0.x`），macOS 继续 `1.x`。两者共用同一个 GitHub 仓库和 Release 页面，附件按平台区分：

```
LabArchive-1.0.5.zip               macOS
LabArchive-win-0.3.0-x64.zip       Windows（绿色免安装）
```

## 目录

```
win/
├── version.props                  Windows 版本号（发布脚本和打包都读这里）
├── RELEASENOTES.md                更新公告，按 # 版本号 分节
├── LabArchive.sln                 仅含跨平台库和测试（可在任意系统上构建）
├── src/
│   ├── LabArchive.Core/           可移植逻辑，不引用 WinUI
│   ├── LabArchive.Scene/          2.0 台面场景内核：投影、布局、命中、JSON（纯 net8.0）
│   └── LabArchive.App/            WinUI 3 界面，只能在 Windows 上构建
├── tests/
│   ├── LabArchive.Core.Tests/     xUnit 测试，Linux / macOS / Windows 都能跑
│   └── LabArchive.Scene.Tests/    场景内核测试
├── build/publish.ps1              出绿色 zip
└── artifacts/                     打包输出（已忽略）
```

2.0 场景文档样例在仓库根目录 `samples/scene.json`。

`LabArchive.App` 不在解决方案里，因为它的目标框架是 `net8.0-windows`，放进解决方案会让非 Windows 机器上的 `dotnet test` 失败。

## 开发

核心逻辑（可在本机验证）：

```sh
dotnet test win/LabArchive.sln
```

场景内核单独跑：

```powershell
C:\Users\FT\.dotnet\dotnet.exe test win\tests\LabArchive.Scene.Tests\LabArchive.Scene.Tests.csproj -c Release --nologo
```

坐标、投影公式、图层、布局、命中和 JSON schema 见
[`src/LabArchive.Scene/README.md`](src/LabArchive.Scene/README.md)。

Windows 包（需要 Windows，或者在 GitHub Actions 的 `windows-latest` 上跑）：

```powershell
pwsh win/build/publish.ps1
```

推送 `win-v0.1.1` 标签后，`.github/workflows/windows.yml` 会构建 zip 并作为附件挂到该 Release。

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
| `OriginalSave.swift` | `Core/OriginalSave.cs`、`Core/SourceStamp.cs` | 已完成（备份 + 原子替换、身份戳、复核） |
| `ArchiveApp.swift` | `App/` 主窗口 | 已完成（文件夹树、分组列表、多词搜索、类型筛选、排序、含子目录开关） |
| `Preview.swift`（图片/PDF/Office） | `App/` 预览面板 | 文本、CSV/TSV 表格、图片已完成；PDF 与 Office 未实现 |
| `ArchiveDocumentEdit.swift`、`SheetGrid.swift`、`FormulaPointing.swift` | `App/` 编辑器 | 文本与 CSV/TSV 已完成；XLSX 未移植 |
| `ImageJReceipt.swift`、`ExperimentDestination.swift` | `Core/ImageJ*.cs` | 待移植 |
| `SpecialistFormats.swift`、`NativeRoundTrip.swift` | `Core/` 路由 | 待移植 |
| `UpdateCheck.swift`、`ReleaseNotes.swift` | `Core/UpdateCheck.cs` | 已完成（公告解析、版本比较、按平台拼附件名，界面已接） |
| `qa/*Cases.swift` | `tests/LabArchive.Core.Tests/` | 已移植 CSV、文本编码、扫描相关用例 |

## 已验证 / 未验证

已验证（本机 macOS，`dotnet test`）：核心库的 CSV/TSV 方言、原样字节保留、UTF-8/UTF-16 BOM 校验、截断预览、扫描分组、多词搜索、目录替换检测、自然排序。

已验证（本机 Windows，`dotnet test`）：上述全部用例，另外还有 Windows 下的文件系统身份（`GetFileInformationByHandle`）、备份与原子替换。

已验证（本机 Windows，`dotnet test`）：场景内核的投影 golden 值、反投影、旋转矩形命中、确定性布局、JSON round-trip 与中文名（103 个用例）。

已验证（本机 Windows，手动操作界面）：打开档案、文件夹树、分组列表、多词搜索、按类型筛选（与搜索叠加生效）、文本预览、CSV/TSV 表格预览（逗号与分号两种方言）、图片预览、进入编辑、修改单元格后保存到原文件（备份生成且内容为改动前版本，其余行原样保留）、保存后列表与预览自动刷新、升级后弹出更新公告。

未验证：排序下拉框、另存副本、用默认应用打开、在资源管理器中显示、更新检查的真实联网流程。

未实现：PDF 与 Office（Word/PPT/XLSX）内嵌预览、XLSX 工作簿编辑、Prism/ImageJ 等原版软件回写。

已知差距：备份文件夹的私有性。macOS 版会拒绝不属于当前用户或对同组可写的备份文件夹，Windows 版没有对应检查——目录只要是档案根内的真实文件夹就接受。
