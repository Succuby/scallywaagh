using System.Text;
using ScallyWaagh.Core;
using ScallyWaagh.GameAdapters;

namespace ScallyWaagh.Tests;

public class IniDocumentTests
{
    [Fact]
    public void Round_trip_without_changes_is_byte_identical()
    {
        var bytes = File.ReadAllBytes(TestData.Fixture("satisfactory-GameUserSettings.ini"));
        Assert.Equal(bytes, IniDocument.Parse(bytes).ToBytes());
    }

    [Theory]
    [InlineData(true, "\r\n")]
    [InlineData(false, "\n")]
    public void Encoding_bom_and_line_endings_are_preserved(bool bom, string nl)
    {
        var text = $"; comment{nl}[A]{nl}Key = 1{nl}Other=x{nl}";
        var bytes = (bom ? new byte[] { 0xEF, 0xBB, 0xBF } : []).Concat(Encoding.UTF8.GetBytes(text)).ToArray();
        var doc = IniDocument.Parse(bytes);
        doc.Set("A", "Key", "2");
        var expected = (bom ? new byte[] { 0xEF, 0xBB, 0xBF } : []).Concat(Encoding.UTF8.GetBytes(text.Replace("Key = 1", "Key = 2"))).ToArray();
        Assert.Equal(expected, doc.ToBytes());
    }

    [Fact]
    public void Unknown_keys_are_never_created()
    {
        var doc = IniDocument.Parse(Encoding.UTF8.GetBytes("[A]\nKey=1\n"));
        Assert.Throws<AdapterFormatException>(() => doc.Set("A", "Missing", "1"));
        Assert.Throws<AdapterFormatException>(() => doc.Set("B", "Key", "1"));
    }

    [Fact]
    public void Tuple_entries_change_only_their_value()
    {
        var doc = IniDocument.Parse(Encoding.UTF8.GetBytes("[S]\nmIntValues = ((\"sg.A3\", 3),(\"sg.B\", 3))\n"));
        doc.SetTuple("S", "mIntValues", "sg.A3", "1");
        Assert.Equal("1", doc.GetTuple("S", "mIntValues", "sg.A3"));
        Assert.Equal("3", doc.GetTuple("S", "mIntValues", "sg.B"));
    }
}

public class SatisfactoryAdapterTests
{
    static (TempDir, string, SatisfactoryAdapter) Setup()
    {
        var t = new TempDir();
        var path = t.File("GameUserSettings.ini");
        File.Copy(TestData.Fixture("satisfactory-GameUserSettings.ini"), path);
        return (t, path, new SatisfactoryAdapter(path));
    }

    [Fact]
    public void Reads_the_verified_fixture()
    {
        var (t, _, a) = Setup();
        using var _t = t;
        var cur = a.ReadCurrent();
        Assert.Equal("0", cur["sg.ShadowQuality"]);
        Assert.Equal("4096x2160", cur["resolution"]);
        Assert.Equal("60.000000", cur["r.screenpercentage"]);
        Assert.Equal("0.000000", cur["FrameRateLimit"]);
        Assert.Equal("False", cur["bUseVSync"]);
    }

    [Fact]
    public void Writing_a_quality_group_updates_both_copies_and_nothing_else()
    {
        var (t, path, a) = Setup();
        using var _t = t;
        var before = File.ReadAllLines(path);

        a.Write(new Dictionary<string, string> { ["sg.ShadowQuality"] = "2", ["FrameRateLimit"] = "60.000000" });

        var after = File.ReadAllLines(path);
        Assert.Equal(before.Length, after.Length);
        var changed = before.Zip(after).Where(p => p.First != p.Second).ToList();
        Assert.Equal(3, changed.Count); // [ScalabilityGroups] line, mIntValues line, FrameRateLimit line
        Assert.Contains(after, l => l == "sg.ShadowQuality = 2");
        Assert.Contains("(\"sg.ShadowQuality\", 2)", File.ReadAllText(path));
        Assert.Equal("2", a.ReadCurrent()["sg.ShadowQuality"]);
    }

    [Fact]
    public void Unexpected_version_fails_closed()
    {
        var (t, path, a) = Setup();
        using var _t = t;
        File.WriteAllText(path, File.ReadAllText(path).Replace("\nVersion = 5", "\nVersion = 9"));
        Assert.False(a.Probe().ConfigFound);
        Assert.Throws<AdapterFormatException>(() => a.ReadCurrent());
    }

    [Fact]
    public void Read_only_files_are_refused()
    {
        var (t, path, a) = Setup();
        using var _t = t;
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try { Assert.Throws<UnauthorizedAccessException>(() => a.Write(new Dictionary<string, string> { ["bUseVSync"] = "True" })); }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    }
}

public class ValheimAdapterTests
{
    [Fact]
    public void Motion_blur_off_also_updates_preset_copies()
    {
        var reg = TestData.ValheimRegistry();
        var a = new ValheimAdapter(reg);
        a.Write(new Dictionary<string, string> { ["MotionBlur_h2158824370"] = "0" });
        Assert.Equal(0, reg.Values["MotionBlur_h2158824370"]);
        Assert.Equal(0, reg.Values["Quality_m_motionBlur_h109877010"]);
        Assert.Equal(0, reg.Values["Balanced_m_motionBlur_h2221334077"]);
        Assert.False(reg.Values.ContainsKey("VeryLow_m_motionBlur_h3684488787")); // absent copies are not created
    }

    [Fact]
    public void Missing_values_are_not_created()
    {
        var reg = TestData.ValheimRegistry();
        reg.Values.Remove("Bloom_h211510662");
        Assert.Throws<AdapterFormatException>(() => new ValheimAdapter(reg).Write(new Dictionary<string, string> { ["Bloom_h211510662"] = "0" }));
        Assert.False(reg.Values.ContainsKey("Bloom_h211510662"));
    }

    [Fact]
    public void Backup_and_restore_return_exact_values()
    {
        using var t = new TempDir();
        var reg = TestData.ValheimRegistry();
        var a = new ValheimAdapter(reg);
        var original = new Dictionary<string, int>(reg.Values);
        var b = a.CreateBackup(t.Path);
        a.Write(new Dictionary<string, string> { ["MotionBlur_h2158824370"] = "0", ["Bloom_h211510662"] = "0" });
        a.Restore(b);
        Assert.Equal(original.OrderBy(k => k.Key), reg.Values.OrderBy(k => k.Key));
    }
}
