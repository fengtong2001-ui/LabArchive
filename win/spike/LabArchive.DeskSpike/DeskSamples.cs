#nullable enable
using System;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace LabArchive.DeskSpike;

internal enum DeskSpot { Shelf, Lamp, Drawer, Tubes, Reagents, LeftStack, MiddleStack, Folder, LoosePapers, Notebook }
internal enum PaperKind { Experiment, Sample, Instrument }

internal sealed record DemoPaper(string Id, string Title, PaperKind Kind, DeskSpot Spot, string[][] Rows)
{
    internal string Category => DeskSamples.Category(Kind);

    internal bool Matches(string query) =>
        Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Category.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Array.Exists(Rows, row => Array.Exists(row, value => value.Contains(query, StringComparison.OrdinalIgnoreCase)));
}

internal static class DeskSamples
{
    internal static readonly DemoPaper[] Papers =
    [
        new("EXP-024", "缓冲液配制记录", PaperKind.Experiment, DeskSpot.LeftStack,
            [["01", "磷酸盐缓冲液", "pH 7.40"], ["02", "稀释液", "配制完成"], ["03", "空白对照", "澄清"]]),
        new("SMP-018", "低温样品登记", PaperKind.Sample, DeskSpot.MiddleStack,
            [["A-01", "培养上清", "−80 °C"], ["A-02", "空白样品", "−80 °C"], ["A-03", "标准品", "−20 °C"]]),
        new("EXP-027", "每日培养观察", PaperKind.Experiment, DeskSpot.Folder,
            [["A-01", "复苏培养", "澄清，无沉淀"], ["A-02", "空白对照", "无明显变化"], ["A-03", "平行样", "待复查"]]),
        new("INS-006", "离心机检查表", PaperKind.Instrument, DeskSpot.LoosePapers,
            [["01", "转子", "安装到位"], ["02", "配平", "通过"], ["03", "舱盖联锁", "正常"]]),
        new("SMP-032", "试管架样品清单", PaperKind.Sample, DeskSpot.Tubes,
            [["A1", "标准溶液", "在架"], ["A2", "对照样品", "在架"], ["B1", "培养上清", "待取"]]),
        new("SMP-041", "试剂批次档案", PaperKind.Sample, DeskSpot.Reagents,
            [["R-01", "磷酸盐缓冲液", "已开封"], ["R-02", "清洗液", "未开封"], ["R-03", "去离子水", "当日配制"]]),
        new("INS-011", "显微镜使用日志", PaperKind.Instrument, DeskSpot.LoosePapers,
            [["01", "物镜", "40×"], ["02", "照明", "正常"], ["03", "清洁", "完成"]]),
        new("EXP-029", "染色结果复核", PaperKind.Experiment, DeskSpot.Folder,
            [["A-01", "实验组", "待复查"], ["A-02", "空白对照", "合格"], ["A-03", "平行样", "合格"]])
    ];

    internal static readonly string[] DrawerFolders =
        ["实验方案与原始记录", "低温样品归档", "培养与观察", "仪器维护", "试剂与耗材"];

    internal static string Category(PaperKind kind) => kind switch
    {
        PaperKind.Experiment => "实验记录",
        PaperKind.Sample => "样品档案",
        _ => "仪器日志"
    };
}

internal sealed record DeskRegion(DeskSpot Spot, string Label, Rect Bounds, Point[]? Outline = null)
{
    internal DeskRegion(DeskSpot spot, string label, double x, double y, double width, double height)
        : this(spot, label, new Rect(x, y, width, height)) { }

    internal Geometry CreateGeometry(bool local = false)
    {
        if (Outline is null)
        {
            return new RectangleGeometry
            {
                Rect = new Rect(local ? 0 : Bounds.X, local ? 0 : Bounds.Y, Bounds.Width, Bounds.Height)
            };
        }

        var figure = new PathFigure { StartPoint = Position(Outline[0]), IsClosed = true, IsFilled = true };
        for (var index = 1; index < Outline.Length; index++)
            figure.Segments.Add(new LineSegment { Point = Position(Outline[index]) });
        return new PathGeometry { Figures = new PathFigureCollection { figure } };

        Point Position(Point p) => local ? new Point(p.X - Bounds.X, p.Y - Bounds.Y) : p;
    }

    internal static readonly DeskRegion[] All =
    [
        new(DeskSpot.Shelf, "墙上资料架", 412, 262, 1023, 91),
        new(DeskSpot.Lamp, "台灯 · 专注模式", new Rect(49, 346, 344, 399),
            [new(49, 737), new(49, 688), new(63, 664), new(80, 453), new(242, 386), new(269, 346),
             new(298, 346), new(321, 382), new(357, 404), new(393, 447), new(371, 479), new(299, 494),
             new(275, 475), new(270, 413), new(109, 481), new(114, 653), new(158, 669), new(166, 717),
             new(144, 741), new(80, 745)]),
        new(DeskSpot.Drawer, "抽屉柜", new Rect(164, 465, 262, 325),
            [new(194, 465), new(277, 467), new(299, 494), new(380, 470), new(419, 470), new(426, 580),
             new(402, 790), new(180, 786), new(164, 581)]),
        new(DeskSpot.Tubes, "试管架", 478, 414, 233, 146),
        new(DeskSpot.Reagents, "试剂瓶", 844, 362, 542, 207),
        new(DeskSpot.LeftStack, "左侧纸叠", new Rect(411, 568, 194, 210),
            [new(473, 568), new(585, 570), new(604, 600), new(567, 771), new(553, 778), new(423, 774), new(411, 730)]),
        new(DeskSpot.MiddleStack, "中间纸叠", new Rect(587, 575, 171, 204),
            [new(627, 575), new(751, 579), new(758, 606), new(725, 779), new(593, 775), new(587, 740)]),
        new(DeskSpot.Folder, "打开的文件夹", new Rect(745, 529, 249, 301),
            [new(745, 809), new(783, 613), new(910, 529), new(920, 551), new(917, 602), new(990, 606),
             new(994, 627), new(969, 817), new(955, 830), new(773, 823)]),
        new(DeskSpot.LoosePapers, "右侧散纸", new Rect(1018, 573, 267, 239),
            [new(1018, 611), new(1070, 608), new(1079, 587), new(1117, 598), new(1134, 573), new(1285, 628),
             new(1237, 732), new(1238, 812), new(1040, 804), new(1030, 774), new(1019, 768), new(1029, 743)]),
        new(DeskSpot.Notebook, "深蓝记录本 · 最近打开", new Rect(1286, 585, 270, 254),
            [new(1286, 630), new(1299, 615), new(1461, 585), new(1555, 780), new(1552, 804),
             new(1356, 839), new(1350, 811)])
    ];
}
