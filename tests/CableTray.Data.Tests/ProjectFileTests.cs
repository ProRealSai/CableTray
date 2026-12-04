using CableTray.Data.Projects;
using CableTray.Domain;

namespace CableTray.Data.Tests;

/// <summary>
/// 工程存档的读写与校验。每个测试用独立的临时目录，互不干扰。
/// </summary>
public sealed class ProjectFileTests : IDisposable
{
    private readonly string _directory;

    public ProjectFileTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"cabletray-proj-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
    }

    private string PathOf(string name) => Path.Combine(_directory, name);

    private static ProjectDocument SampleDocument() => new()
    {
        Name = "1#变电所 A 段线槽",
        Code = "E-2026-014",
        Designer = "周",
        Note = "含消防回路，需按 35% 复核",
        OuterWidth = 200,
        OuterHeight = 70,
        Thickness = 1.5,
        LimitPercent = 40,
        Cables =
        [
            new ProjectCableLine { Model = "YJV-4×50", Kind = CableKind.Cable, OuterDiameter = 32.0, Quantity = 4 },
            new ProjectCableLine { Model = "YJV-4×25", Kind = CableKind.Cable, OuterDiameter = 25.5, Quantity = 3 },
            new ProjectCableLine { Model = "BV-2.5", Kind = CableKind.Wire, OuterDiameter = 3.8, Quantity = 12 }
        ]
    };

    [Fact]
    public void RoundTrip_KeepsEveryField()
    {
        string path = PathOf("sample.ctproj");
        ProjectFile.Save(path, SampleDocument());

        var loaded = ProjectFile.Load(path);

        Assert.Equal(ProjectDocument.CurrentVersion, loaded.FormatVersion);
        Assert.Equal("1#变电所 A 段线槽", loaded.Name);
        Assert.Equal("E-2026-014", loaded.Code);
        Assert.Equal("周", loaded.Designer);
        Assert.Equal("含消防回路，需按 35% 复核", loaded.Note);
        Assert.Equal(200, loaded.OuterWidth);
        Assert.Equal(70, loaded.OuterHeight);
        Assert.Equal(1.5, loaded.Thickness);
        Assert.Equal(40, loaded.LimitPercent);

        Assert.Equal(3, loaded.Cables.Count);
        Assert.Equal("YJV-4×50", loaded.Cables[0].Model);
        Assert.Equal(CableKind.Wire, loaded.Cables[2].Kind);
        Assert.Equal(3.8, loaded.Cables[2].OuterDiameter);
        Assert.Equal(12, loaded.Cables[2].Quantity);
    }

    [Fact]
    public void RoundTrip_RecomputesSameGeometry()
    {
        // 存档只存输入，重新打开后算出的尺寸必须和存之前一致
        string path = PathOf("geometry.ctproj");
        var original = SampleDocument();
        ProjectFile.Save(path, original);

        var loaded = ProjectFile.Load(path);

        Assert.Equal(original.ToTray().InnerWidth, loaded.ToTray().InnerWidth, 6);
        Assert.Equal(original.ToTray().InnerHeight, loaded.ToTray().InnerHeight, 6);

        var items = loaded.ToItems();
        Assert.Equal(3, items.Count);
        Assert.Equal(new[] { 0, 1, 2 }, items.Select(i => i.SortOrder).ToArray());
    }

    [Fact]
    public void Save_AppendsExtensionWhenMissing()
    {
        string path = PathOf("未带扩展名");
        ProjectFile.Save(path, SampleDocument());

        Assert.True(File.Exists(path + ProjectFile.Extension));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Save_KeepsChineseReadable()
    {
        string path = PathOf("readable.ctproj");
        ProjectFile.Save(path, SampleDocument());

        string json = File.ReadAllText(path);

        Assert.Contains("1#变电所 A 段线槽", json);
        Assert.Contains("YJV-4×50", json);
        Assert.DoesNotContain("\\u", json);
    }

    [Fact]
    public void Save_WritesKindAsText()
    {
        // 枚举写成字符串，人工比对存档时不用反查数字
        string path = PathOf("kind.ctproj");
        ProjectFile.Save(path, SampleDocument());

        string json = File.ReadAllText(path);
        Assert.Contains("\"kind\": \"wire\"", json);
    }

    [Fact]
    public void Save_LeavesNoTempFile()
    {
        string path = PathOf("atomic.ctproj");
        ProjectFile.Save(path, SampleDocument());

        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void Save_OverwritesExistingFile()
    {
        string path = PathOf("overwrite.ctproj");
        ProjectFile.Save(path, SampleDocument());

        var second = SampleDocument();
        second.Name = "改名后的工程";
        second.OuterWidth = 300;
        ProjectFile.Save(path, second);

        var loaded = ProjectFile.Load(path);
        Assert.Equal("改名后的工程", loaded.Name);
        Assert.Equal(300, loaded.OuterWidth);
    }

    [Fact]
    public void Deserialize_RejectsNewerFormatVersion()
    {
        string json = """
            {
              "formatVersion": 99,
              "name": "future",
              "outerWidth": 200,
              "outerHeight": 70,
              "thickness": 1.5,
              "limitPercent": 40,
              "cables": []
            }
            """;

        var ex = Assert.Throws<InvalidDataException>(() => ProjectFile.Deserialize(json));
        Assert.Contains("更新版本", ex.Message);
    }

    [Fact]
    public void Deserialize_RejectsEmptyContent()
    {
        Assert.Throws<InvalidDataException>(() => ProjectFile.Deserialize("   "));
    }

    [Fact]
    public void Deserialize_RejectsBrokenJson()
    {
        var ex = Assert.Throws<InvalidDataException>(() => ProjectFile.Deserialize("{ not json"));
        Assert.Contains("JSON", ex.Message);
    }

    [Fact]
    public void Deserialize_RejectsNonPositiveTraySize()
    {
        var document = SampleDocument();
        document.OuterWidth = 0;

        var ex = Assert.Throws<InvalidDataException>(
            () => ProjectFile.Deserialize(ProjectFile.Serialize(document)));
        Assert.Contains("线槽尺寸无效", ex.Message);
    }

    [Fact]
    public void Deserialize_RejectsTrayThinnerThanCavity()
    {
        // 壁厚大到把内腔吃掉，应当拒绝而不是算出负面积
        var document = SampleDocument();
        document.OuterWidth = 4;
        document.Thickness = 2.5;

        var ex = Assert.Throws<InvalidDataException>(
            () => ProjectFile.Deserialize(ProjectFile.Serialize(document)));
        Assert.Contains("线槽尺寸无效", ex.Message);
    }

    [Fact]
    public void Deserialize_RejectsLimitOutOfRange()
    {
        var document = SampleDocument();
        document.LimitPercent = 140;

        var ex = Assert.Throws<InvalidDataException>(
            () => ProjectFile.Deserialize(ProjectFile.Serialize(document)));
        Assert.Contains("允许满槽率", ex.Message);
    }

    [Fact]
    public void Deserialize_RejectsNegativeQuantity()
    {
        var document = SampleDocument();
        document.Cables[1].Quantity = -3;

        var ex = Assert.Throws<InvalidDataException>(
            () => ProjectFile.Deserialize(ProjectFile.Serialize(document)));
        Assert.Contains("第 2 条线缆", ex.Message);
    }

    [Fact]
    public void Deserialize_TrimsModelAndAllowsEmptyList()
    {
        var document = SampleDocument();
        document.Name = "   ";
        document.Cables[0].Model = "  YJV-4×95  ";
        document.Cables.RemoveRange(1, 2);

        var loaded = ProjectFile.Deserialize(ProjectFile.Serialize(document));

        Assert.Equal("未命名工程", loaded.Name);
        Assert.Equal("YJV-4×95", loaded.Cables[0].Model);
        Assert.Single(loaded.Cables);
    }

    [Fact]
    public void Deserialize_ToleratesNullCableArray()
    {
        string json = """
            {
              "formatVersion": 1,
              "name": "空清单",
              "outerWidth": 200,
              "outerHeight": 70,
              "thickness": 1.5,
              "limitPercent": 40,
              "cables": null
            }
            """;

        var loaded = ProjectFile.Deserialize(json);
        Assert.Empty(loaded.Cables);
    }

    [Fact]
    public void TryLoad_ReportsMissingFileWithoutThrowing()
    {
        bool ok = ProjectFile.TryLoad(PathOf("nope.ctproj"), out var document, out var error);

        Assert.False(ok);
        Assert.Null(document);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Create_CapturesCurrentState()
    {
        var tray = new TrayProfile(300, 100, 2.0);
        var items = new[]
        {
            new CableItem { Model = "YJV-4×95", Kind = CableKind.Cable, OuterDiameter = 46, Quantity = 3, SortOrder = 0 }
        };

        var document = ProjectDocument.Create(tray, 35, items, "测试工程", "P-01", "李");

        Assert.Equal("测试工程", document.Name);
        Assert.Equal("P-01", document.Code);
        Assert.Equal(35, document.LimitPercent);
        Assert.Equal(300, document.OuterWidth);
        Assert.Equal(2.0, document.Thickness);
        Assert.Single(document.Cables);
        Assert.Equal(46, document.Cables[0].OuterDiameter);
        Assert.Equal(3, document.Cables[0].Quantity);
    }
}
