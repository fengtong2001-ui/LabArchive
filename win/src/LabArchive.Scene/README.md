# LabArchive.Scene · 实验台面场景内核

2.0 台面的共享几何与数据层。纯 `net8.0`，不引用 WinUI、Windows App SDK 或任何 Windows 专属 API，
Windows 和 macOS 渲染器可以共用同一份布局、命中和 JSON。

```
src/LabArchive.Scene/
├── Vec2.cs Vec3.cs SceneBounds.cs SceneRect.cs Geometry2D.cs
├── DeskProjection.cs Camera.cs Parallax.cs
├── SceneLayer.cs SceneObject.cs FolderStack.cs Sheet.cs Drawer.cs Shelf.cs
├── SceneDocument.cs SceneSerializer.cs
├── DeskLayout.cs StableHash.cs SceneHitTester.cs
└── README.md
```

## 坐标约定

- 世界坐标：`x` 向右，`y` 向台面深处（0 是台面前沿，约 1293 是后沿墙面），`z` 向上。
- 屏幕坐标：`x` 向右，`y` 向下，原点在画布左上角。
- 设计画布 2560 × 1600（16:10），逻辑像素 1x；所有尺寸都是世界单位，渲染器按 DPI 缩放。
- 台面安全区固定为 `x 150…2410`、`y 130…1470`。16:9 不改变世界坐标，只把画布上下各裁 80px，
  可见区为 `y 80…1520`，安全区仍完整可见。
- 旋转只发生在台面平面内（绕 Z 轴），单位是度；纸张最大 ±20°。

## 投影

60° 正交投影，无横向错切：

```
screen.x = world.x
screen.y = 1500 - world.y * 0.8660254 - world.z * 0.5
```

反投影到固定高度 `z` 的平面：

```
world.x = screen.x
world.z = z
world.y = (1500 - screen.y - z * 0.5) / 0.8660254
```

golden 值：

| 世界坐标 | 屏幕坐标 |
| --- | --- |
| `(0, 0, 0)` | `(0, 1500)` |
| `(0, 100, 0)` | `(0, 1413.3975)` |
| `(0, 0, 100)` | `(0, 1450)` |

`Camera` 在投影之后做 `(projected * Zoom) + Pan`。`ZoomAt(anchor, factor)` 保持锚点下的
世界位置不动；缩放范围 0.25…4。

视差三层由 `Parallax` 提供，归一化指针分量在 `[-1, 1]`：

| 层 | 系数 | 最大偏移 |
| --- | --- | --- |
| 背景 `Background` | -1.0（反向） | 每轴 3px |
| 中景 `Midground` | +0.5 | 每轴 3px |
| 前景 `Foreground` | +1.0 | 每轴 3px |

`ui_native` 与 `fx_light` 不参与视差。

## 图层

由远到近，枚举值同时决定命中优先级：

| 值 | 名称 | 内容 | 视差 |
| --- | --- | --- | --- |
| 0 | `bg_wall` | 墙面、挡水条 | 背景 |
| 1 | `bg_bench` | 不锈钢台面、前沿 | 背景 |
| 2 | `rack_wall` | 墙面资料架 | 背景 |
| 3 | `props_far` | 台灯、管架、试剂架 | 中景 |
| 4 | `cabinet` | 抽屉柜 | 中景 |
| 5 | `stacks` | 文件夹 / 纸堆 | 中景 |
| 6 | `props_near` | 散落纸张、移液器、镊子 | 前景 |
| 7 | `ui_native` | 搜索、筛选、数量标签 | 无 |
| 8 | `fx_light` | 暖光池、暗角（可选） | 无 |

## 场景模型

- `SceneObject`：`Id`、`Label`、`Layer`、`Position`、`Rotation`、`Z`、`Size`、`Visible`。
  `Bounds` 是绕中心旋转后的 `SceneRect`。
- `FolderStack`：`Count`、`State`（`closed` / `half` / `open`）。
  - 厚度 `min(64, 8 + count * 1.5)`。
  - 扇形最多显示 5 张，角度在 −14°…+14° 之间均匀分布，绕左后角 `LeftRearCorner` 旋转。
- `Sheet`：`Variant`（`flat` / `curledCorner` / `creased`）、`Thickness`（4 / 8 / 16 / 32）。
  - 内容内缩 9% × 7%，卷角占右下 12%。
  - 旋转限制 ±20°，`IsRotationValid` 不会静默改值。
- `Drawer`：`State`（`closed` / `mid` / `open`），行程 0 / 130 / 260。
  面板沿世界 `-Y` 向观察者滑出，`PanelPosition` 同时用于命中和绘制。
- `Shelf`：`Groups` → `Boxes`。整排 1023 × 91，盒子的世界矩形由 `GetBoxBounds` 均分得到，
  `HitTestBox` 可进一步命中具体盒子。

## 确定性布局

`DeskLayout.Create(folders, files, options)` 生成 `SceneDocument`：

1. 名称先做 FNV-1a 稳定 hash（不用 `string.GetHashCode`，避免进程随机化）。
2. hash 决定文件夹 ±8°、纸张 ±14° 的轻微旋转，以及单元格内 ≤12 单位的偏移。
3. 所有对象按旋转后的 AABB 计算统一单元格，单元格之间保留 gutter；对象中心和抖动都被限制在
   自己单元格内，因此任意两个旋转矩形都不会重叠。
4. 依次尝试 `Gap`、`Gap/2`、`Gap/4` … 0，尽量保留间距；仍然放不下时抛出
   `LayoutCapacityException`，不会偷偷重叠。
5. 同一输入永远得到同一份几何和同一份 JSON；列表顺序参与输入，调用者应保持稳定排序。

安全区始终是 `x 150…2410`、`y 130…1470`；`DeskLayoutOptions.Aspect` 只影响 `Canvas.Aspect` 和
`VisibleArea`。

## 命中

`SceneHitTester.HitTest(document, point)` 返回 `SceneHit`：

- 每个对象使用自己的多边形（默认是旋转矩形四角），**不用 AABB**；边界算命中。
- 先比较 `SceneLayer`，再比较 `Z`，取最上层。
- 结果里的 `ObjectId` 就是 `SceneObject.Id`，可直接路由到 UI。
- `HitTestAll` 返回从近到远的完整列表；`Visible == false` 的对象会被忽略。

## JSON

`SceneDocument` 带 `schemaVersion`（当前为 1）。序列化使用 `System.Text.Json`：

- 属性 camelCase，枚举 snake_case（`bg_wall`、`folderStack`、`curled_corner`）。
- 中文名不转义，直接以 UTF-8 写入和读取。
- 多态通过 `kind` 判别：`folderStack` / `sheet` / `drawer` / `shelf`。
- `Vec2` / `SceneBounds` 的计算属性不会写入 JSON。
- 读取比当前更新的 `schemaVersion` 会抛 `JsonException`。

最小结构：

```json
{
  "schemaVersion": 1,
  "name": "实验台面 · 示例",
  "canvas": {
    "width": 2560,
    "height": 1600,
    "aspect": "wide16x10",
    "safeArea": { "minX": 150, "minY": 130, "maxX": 2410, "maxY": 1470 }
  },
  "objects": [
    {
      "kind": "folderStack",
      "id": "folder-01",
      "label": "样品采集",
      "layer": "stacks",
      "position": { "x": 556.4, "y": 531.4 },
      "rotation": 5.13,
      "z": 0,
      "size": { "x": 400, "y": 350 },
      "count": 6,
      "state": "half",
      "visible": true
    },
    {
      "kind": "sheet",
      "id": "sheet-01",
      "label": "样品登记",
      "layer": "props_near",
      "position": { "x": 1031.2, "y": 841.4 },
      "rotation": -6.2,
      "z": 3,
      "size": { "x": 330, "y": 440 },
      "variant": "curled_corner",
      "thickness": 8,
      "cornerCurl": 0.12,
      "creasePosition": 0.5,
      "visible": true
    }
  ]
}
```

完整样例见 [`samples/scene.json`](../../../samples/scene.json)。

## 跑测试

在仓库根目录：

```powershell
C:\Users\FT\.dotnet\dotnet.exe test win\tests\LabArchive.Scene.Tests\LabArchive.Scene.Tests.csproj -c Release --nologo
C:\Users\FT\.dotnet\dotnet.exe build win\LabArchive.sln -c Release --nologo
```

当前测试 103 个，覆盖投影 golden 值、反投影、旋转矩形内/外/边界命中、最上层命中、
扇形角度、抽屉行程、数量→厚度、确定性布局、不重叠、安全区、JSON round-trip、中文名、
相机 pan/zoom/视差。

## 已知限制

- 布局按统一单元格排布。安全区物理容量有限，超过容量（例如几百个 400×350 文件夹）会抛
  `LayoutCapacityException`，调用方需要分页或改用放大进入某一堆的视图。密度较高时布局会先
  按 1 → 0.75 → 0.5 → 0.25 → 0 逐步降低旋转，尽量保留轻微倾斜。
- 布局只自动放置文件夹和纸张；资料架、抽屉、台灯等道具由场景内容手工添加。
- 没有动画、时间轴或渲染指令，只有纯几何和数据。
- 命中是对象级多边形；资料架的单个盒子需要额外调用 `Shelf.HitTestBox`。
- 16:9 只做上下裁切，不重新排布。
