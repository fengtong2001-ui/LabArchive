using Windows.Foundation;

namespace LabArchive.DeskSpike;

internal sealed class Paper(string title, string category, string text, Point position, double angle, int stock)
{
    public string Title { get; } = title;
    public string Category { get; } = category;
    public string Text { get; set; } = text;
    public Point Position { get; set; } = position;
    public double Angle { get; } = angle;
    public int Stock { get; } = stock;

    public bool Matches(string query) =>
        Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Category.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Text.Contains(query, StringComparison.OrdinalIgnoreCase);
}

internal sealed class Folder(string title, string code, Point position, int stock, IReadOnlyList<Paper> papers)
{
    public string Title { get; } = title;
    public string Code { get; } = code;
    public Point Position { get; } = position;
    public int Stock { get; } = stock;
    public IReadOnlyList<Paper> Papers { get; } = papers;
    public bool IsOpen { get; set; }
}

internal sealed class SceneModel
{
    public const int StressPaperCount = 168;
    public const int PaperCount = 32;
    public const int TotalStressPaperCount = PaperCount + StressPaperCount;

    public IReadOnlyList<Paper> LoosePapers { get; }
    public IReadOnlyList<Folder> Folders { get; }

    public SceneModel()
    {
        string[] titles =
        [
            "样品登记", "温度巡检", "缓冲液配方", "光谱扫描", "离心记录", "培养基批次", "设备点检",
            "显微观察", "移液校准", "空白对照", "滴定记录", "复测申请", "沉淀观察", "试剂盘点",
            "湿度曲线", "器皿清洗", "结晶笔记", "留样交接", "实验复盘", "待办清单"
        ];
        string[] categories = ["实验记录", "样品档案", "仪器日志", "工作便笺"];
        string[] summaries = ["记录初始状态与复测条件", "核对批次和时间，补全备注", "读数已复核，等待下一轮", "周五汇总后转入批次档案"];
        var random = new Random(204);
        var loose = new List<Paper>();
        for (var index = 0; index < titles.Length; index++)
        {
            var row = index / 7;
            var column = index % 7;
            var x = 64 + column * 167 + (row == 2 ? 80 : 0) + random.Next(-10, 11);
            var y = 248 + row * 125 + random.Next(-10, 11);
            loose.Add(new Paper(titles[index], categories[index % categories.Length],
                summaries[index % summaries.Length], new Point(x, y), random.Next(-8, 9), index % 4));
        }

        LoosePapers = loose;
        Folders =
        [
            CreateFolder("样品采集", "SAMPLES", new Point(260, 96), 0,
                ["现场采样", "编号清单", "容器核对", "运输记录", "存放标签", "归档签字"]),
            CreateFolder("仪器校准", "INSTRUMENTS", new Point(827, 104), 1,
                ["校准计划", "初始读数", "标准曲线", "校准偏差", "仪器复检", "校准签字"])
        ];
    }

    public IEnumerable<Paper> CreateStressPapers()
    {
        for (var index = 0; index < StressPaperCount; index++)
        {
            var column = index % 21;
            var row = index / 21;
            yield return new Paper($"样本 {index + 1:000}", "压力测试", "模拟纸片，可编辑。",
                new Point(52 + column * 55, 54 + row * 71), index % 5 - 2, index % 4);
        }
    }

    private static Folder CreateFolder(string title, string code, Point position, int stock, string[] titles)
    {
        var papers = titles.Select((name, index) =>
        {
            var slot = index - 2.5;
            return new Paper(name, title, $"第 {index + 1} 张记录。请核对批次与实验日期。",
                new Point(position.X + 27 + slot * 73, position.Y + 90 + Math.Abs(slot) * 6),
                slot * 4.5, stock);
        }).ToArray();
        return new Folder(title, code, position, stock, papers);
    }
}
