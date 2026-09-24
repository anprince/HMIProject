using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>
/// 块读合并/展开单元测试（此前该路径零覆盖，所有引擎用例都用 MergeGap=0 禁用合并）。
/// <para>
/// 覆盖：带地址间隔的解码错位（红用例）、混合字宽、位区块按位展开、位区与字区分离、
/// 位/字两组批上限、地址边界拆块、MergeGap=0 透传与既有兼容分支。
/// </para>
/// </summary>
public class PollEngineMergeTests
{
    private static TagValue Block(string tagId, DataType type, object raw)
        => new(tagId, type, raw, Quality.Good, DateTime.UtcNow);

    /// <summary>把若干 short 打包成块读返回的字节数组（每字 2 字节，小端）</summary>
    private static byte[] Words(params short[] words)
    {
        var bytes = new byte[words.Length * 2];
        for (int i = 0; i < words.Length; i++)
            BitConverter.GetBytes(words[i]).CopyTo(bytes, i * 2);
        return bytes;
    }

    /// <summary>按 CDAB（字内大端）打包 16 位字，模拟信捷/汇川/Modbus 的协议原始字节</summary>
    private static byte[] WordsCdab(params short[] words)
    {
        var bytes = new byte[words.Length * 2];
        for (int i = 0; i < words.Length; i++)
            RawWordCodec.GetBytes(words[i], WordOrder.CDAB).CopyTo(bytes, i * 2);
        return bytes;
    }

    // ─────────── ExpandResults：解码偏移 ───────────

    [Fact]
    public void ExpandResults_WithAddressGap_DecodesByWordOffset()
    {
        // 块 D0..D3（4 字），成员只有 D0 与 D3 —— 默认 AddressMergeGap=5 下真实存在的形态
        var refs = new[]
        {
            new TagRef("D0", "D0", DataType.Int16),
            new TagRef("D3", "D3", DataType.Int16),
        };
        var merged = new[] { new TagRef("D0", "D0", DataType.Raw, 4) };
        var bytes = Words(100, 200, 300, 400);

        var results = PollEngine.ExpandResults(
            new[] { Block("D0", DataType.Raw, bytes) },
            refs,
            new[] { 0, 0 },
            new[] { 0, 3 },
            WordOrder.DCBA);

        Assert.Equal((short)100, results[0].Raw);
        Assert.Equal((short)400, results[1].Raw); // 旧实现按"紧密排布"算成块内第 1 字 → 会读到 200
    }

    [Fact]
    public void ExpandResults_MixedWordWidths_DecodeFromWordOffset()
    {
        var refs = new[]
        {
            new TagRef("D0", "D0", DataType.Int16),
            new TagRef("D2", "D2", DataType.Int32),
            new TagRef("D6", "D6", DataType.Double),
        };
        var bytes = Words(1000, 1001, 1002, 1003, 1004, 1005, 1006, 1007, 1008, 1009);
        var merged = new[] { new TagRef("D0", "D0", DataType.Raw, 10) };

        var results = PollEngine.ExpandResults(
            new[] { Block("D0", DataType.Raw, bytes) },
            refs,
            new[] { 0, 0, 0 },
            new[] { 0, 2, 6 },
            WordOrder.DCBA);

        Assert.Equal(BitConverter.ToInt16(bytes, 0), results[0].Raw);
        Assert.Equal(BitConverter.ToInt32(bytes, 4), results[1].Raw);  // 字偏移 2 → 字节 4
        Assert.Equal(BitConverter.ToDouble(bytes, 12), results[2].Raw); // 字偏移 6 → 字节 12
    }

    [Fact]
    public void ExpandResults_CdabOrder_DecodesProtocolValue()
    {
        // 同一段字节：按 DCBA 解出的是字节互换的值，按 CDAB 才是协议值
        var refs = new[] { new TagRef("D100", "D100", DataType.Int16) };
        var merged = new[] { new TagRef("D100", "D100", DataType.Raw, 1) };
        var bytes = WordsCdab(1234);

        var cdab = PollEngine.ExpandResults(
            new[] { Block("D100", DataType.Raw, bytes) }, refs, new[] { 0 }, new[] { 0 }, WordOrder.CDAB);
        var dcba = PollEngine.ExpandResults(
            new[] { Block("D100", DataType.Raw, bytes) }, refs, new[] { 0 }, new[] { 0 }, WordOrder.DCBA);

        Assert.Equal((short)1234, cdab[0].Raw);
        Assert.Equal((short)-11772, dcba[0].Raw); // 0xD204 = 1234 的字节互换：修复前界面上就是这个值
    }

    [Fact]
    public void ExpandResults_CdabOrder_Int32LowWordFirst()
    {
        // CDAB：字内大端、低字在前 —— 0x00112233 上线为 [22 33][00 11]
        var refs = new[] { new TagRef("D100", "D100", DataType.Int32) };
        var merged = new[] { new TagRef("D100", "D100", DataType.Raw, 2) };
        var bytes = new byte[] { 0x22, 0x33, 0x00, 0x11 };

        var results = PollEngine.ExpandResults(
            new[] { Block("D100", DataType.Raw, bytes) }, refs, new[] { 0 }, new[] { 0 }, WordOrder.CDAB);

        Assert.Equal(0x00112233, results[0].Raw);
    }

    [Fact]
    public void ExpandResults_AbcdOrder_DecodesBigEndian()
    {
        // 西门子 S7：纯大端 —— 0x00112233 上线为 [00 11][22 33]
        var refs = new[] { new TagRef("DB1.DBD0", "DB1.DBD0", DataType.Int32) };
        var merged = new[] { new TagRef("DB1.DBD0", "DB1.DBD0", DataType.Raw, 2) };
        var bytes = new byte[] { 0x00, 0x11, 0x22, 0x33 };

        var results = PollEngine.ExpandResults(
            new[] { Block("DB1.DBD0", DataType.Raw, bytes) }, refs, new[] { 0 }, new[] { 0 }, WordOrder.ABCD);

        Assert.Equal(0x00112233, results[0].Raw);
    }

    [Fact]
    public void ExpandResults_BitBlock_ExpandsPerPoint()
    {
        var refs = new[]
        {
            new TagRef("M0", "M0", DataType.Bool),
            new TagRef("M1", "M1", DataType.Bool),
            new TagRef("M2", "M2", DataType.Bool),
        };
        var merged = new[] { new TagRef("M0", "M0", DataType.Bool, 3) };

        var results = PollEngine.ExpandResults(
            new[] { Block("M0", DataType.Bool, new[] { true, false, true }) },
            refs,
            new[] { 0, 0, 0 },
            new[] { 0, 1, 2 },
            WordOrder.DCBA);

        Assert.Equal(true, results[0].Raw);
        Assert.Equal(false, results[1].Raw);
        Assert.Equal(true, results[2].Raw);
    }

    [Fact]
    public void ExpandResults_SingleLength_PassesRawThrough()
    {
        var refs = new[] { new TagRef("D0", "D0", DataType.Int16) };

        var results = PollEngine.ExpandResults(
            new[] { Block("D0", DataType.Int16, (short)7) },
            refs,
            new[] { 0 },
            new[] { 0 },
            WordOrder.DCBA);

        Assert.Equal((short)7, results[0].Raw);
        Assert.Equal(Quality.Good, results[0].Quality);
    }

    [Fact]
    public void ExpandResults_ObjectArrayBlock_StaysIndexedByOffset()
    {
        // SimDriver 兼容路径：非 Raw 的块读返回 object[]，按块内偏移取值
        var refs = new[]
        {
            new TagRef("A", "A", DataType.Int16),
            new TagRef("C", "C", DataType.Int16),
        };

        var results = PollEngine.ExpandResults(
            new[] { Block("A", DataType.Int16, new object[] { (short)1, (short)2, (short)3 }) },
            refs,
            new[] { 0, 0 },
            new[] { 0, 2 },
            WordOrder.DCBA);

        Assert.Equal((short)1, results[0].Raw);
        Assert.Equal((short)3, results[1].Raw);
    }

    [Fact]
    public void ExpandResults_PropagatesQualityAndTimestamp()
    {
        var ts = new DateTime(2026, 9, 22, 10, 0, 0, DateTimeKind.Utc);
        var refs = new[] { new TagRef("D0", "D0", DataType.Int16) };

        var results = PollEngine.ExpandResults(
            new[] { new TagValue("D0", DataType.Raw, Words(5), Quality.CommError, ts) },
            refs,
            new[] { 0 },
            new[] { 0 },
            WordOrder.DCBA);

        Assert.Equal(Quality.CommError, results[0].Quality);
        Assert.Equal(ts, results[0].Timestamp);
    }

    // ─────────── MergeTagRefs：分组与批上限 ───────────

    private static TagRef Tag(string address, DataType type = DataType.Int16) => new(address, address, type);

    [Fact]
    public void MergeTagRefs_GapZero_PassesThroughUnchanged()
    {
        var refs = new[] { Tag("D0"), Tag("D1"), Tag("D5") };

        var (merged, origToMerged, origOffset) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 0));

        Assert.Equal(3, merged.Count);
        Assert.All(merged, r => Assert.Equal(1, r.Length));
        Assert.Equal(new[] { 0, 1, 2 }, origToMerged);
        Assert.All(origOffset, o => Assert.Equal(0, o));
    }

    [Fact]
    public void MergeTagRefs_WithinGap_MergesIntoRawWordBlock()
    {
        var refs = new[] { Tag("D0"), Tag("D3") };

        var (merged, _, origOffset) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 5, MaxWords: 120));

        Assert.Single(merged);
        Assert.Equal(DataType.Raw, merged[0].DataType);
        Assert.Equal(4, merged[0].Length); // D0..D3
        Assert.Equal("D0", merged[0].Address);
        Assert.Equal(new[] { 0, 3 }, origOffset);
    }

    [Fact]
    public void MergeTagRefs_BlockLength_CoversMultiWordMembers()
    {
        // D2 声明为 Int32（占 D2+D3 两个字），块长必须覆盖到 D3，
        // 否则该成员会读到块外字节（解码时 remain 不足 → 恒为 0）
        var refs = new[]
        {
            Tag("D0"),
            Tag("D1"),
            Tag("D2", DataType.Int32),
        };

        var (merged, _, origOffset) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 1, MaxWords: 120));

        Assert.Single(merged);
        Assert.Equal(4, merged[0].Length);
        Assert.Equal(new[] { 0, 1, 2 }, origOffset);
    }

    [Fact]
    public void MergeTagRefs_WordBatchLimit_SplitsBlocks()
    {
        var refs = Enumerable.Range(0, 200).Select(i => Tag($"D{i}")).ToArray();

        var (merged, origToMerged, origOffset) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 5, MaxWords: 120));

        Assert.Equal(2, merged.Count);
        Assert.Equal(120, merged[0].Length);
        Assert.Equal(80, merged[1].Length);
        Assert.Equal("D120", merged[1].Address);
        Assert.Equal(0, origOffset[0]);
        Assert.Equal(0, origOffset[120]);      // D120 落在第二块块首
        Assert.Equal(1, origToMerged[120]);
    }

    [Fact]
    public void MergeTagRefs_SingleMemberGroup_KeepsOriginalType()
    {
        // 两个地址相距过远、各自单独成"块"：不构成块，必须保留成员自身类型，
        // 否则驱动会按 Raw 走原始字读（String 等类型会被读错）
        var refs = new[] { Tag("D0"), Tag("D10") };

        var (merged, _, _) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 5, MaxWords: 120));

        Assert.Equal(2, merged.Count);
        Assert.All(merged, r =>
        {
            Assert.Equal(DataType.Int16, r.DataType);
            Assert.Equal(1, r.Length);
        });
    }

    [Fact]
    public void MergeTagRefs_BitArea_ProducesBoolBlockInsteadOfWordBlock()
    {
        var refs = new[]
        {
            Tag("M0", DataType.Bool),
            Tag("M1", DataType.Bool),
            Tag("M2", DataType.Bool),
        };

        var (merged, _, origOffset) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 5, MaxWords: 120, MaxBits: 1920));

        Assert.Single(merged);
        Assert.Equal(DataType.Bool, merged[0].DataType); // 位区必须按位读，不能退回字块
        Assert.Equal(3, merged[0].Length);
        Assert.Equal(new[] { 0, 1, 2 }, origOffset);
    }

    [Fact]
    public void MergeTagRefs_BitArea_UsesBitBatchLimit()
    {
        var refs = Enumerable.Range(0, 30).Select(i => Tag($"M{i}", DataType.Bool)).ToArray();

        var (merged, _, _) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 5, MaxWords: 120, MaxBits: 16));

        Assert.Equal(2, merged.Count);
        Assert.Equal(16, merged[0].Length);
        Assert.Equal(14, merged[1].Length);
        Assert.All(merged, r => Assert.Equal(DataType.Bool, r.DataType));
    }

    [Fact]
    public void MergeTagRefs_BitAndWordAreas_StaySeparate()
    {
        var refs = new[]
        {
            Tag("M0", DataType.Bool),
            Tag("D0"),
            Tag("M1", DataType.Bool),
            Tag("D1"),
        };

        var (merged, _, _) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 5, MaxWords: 120, MaxBits: 1920));

        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, r => r.DataType == DataType.Bool && r.Length == 2);
        Assert.Contains(merged, r => r.DataType == DataType.Raw && r.Length == 2);
    }

    [Fact]
    public void MergeTagRefs_BitAreaWithNonBoolDeclaration_StaysWordBlock()
    {
        // 位区里若声明成 Int16（少数现场用法），保持原有字块行为，不擅自改成位读
        var refs = new[] { Tag("M0"), Tag("M1") };

        var (merged, _, _) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 5, MaxWords: 120, MaxBits: 1920));

        Assert.Single(merged);
        Assert.Equal(DataType.Raw, merged[0].DataType);
    }

    [Fact]
    public void MergeTagRefs_AddressBoundary_SplitsAcrossBoundary()
    {
        var refs = new[] { Tag("D9998"), Tag("D9999"), Tag("D10000"), Tag("D10001") };

        var (merged, _, _) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 5, MaxWords: 120, AddressBoundary: 10000));

        Assert.Equal(2, merged.Count);
        Assert.Equal("D9998", merged[0].Address);
        Assert.Equal(2, merged[0].Length);
        Assert.Equal("D10000", merged[1].Address);
        Assert.Equal(2, merged[1].Length);
    }

    [Fact]
    public void MergeTagRefs_NoBoundaryConfigured_MergesAcross10000()
    {
        var refs = new[] { Tag("D9999"), Tag("D10000") };

        var (merged, _, _) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 5, MaxWords: 120, AddressBoundary: 0));

        Assert.Single(merged);
        Assert.Equal(2, merged[0].Length);
    }

    [Fact]
    public void MergeTagRefs_UnparseableAddress_SplitOutAsSingleRefs()
    {
        var refs = new[]
        {
            new TagRef("Weird", "DB1.DBW0", DataType.Int16),
            new TagRef("D0", "D0", DataType.Int16),
            new TagRef("D1", "D1", DataType.Int16),
        };

        var (merged, _, _) = PollEngine.MergeTagRefs(
            refs, new MergeOptions(GapThreshold: 5, MaxWords: 120));

        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, r => r.TagId == "Weird" && r.Length == 1);
        Assert.Contains(merged, r => r.Length == 2);
    }

    [Fact]
    public void MergeTagRefs_LegacySignature_StillWorks()
    {
        var refs = new[] { Tag("D0"), Tag("D1") };

        var (merged, _, _) = PollEngine.MergeTagRefs(refs, gapThreshold: 5, maxBatchSize: 120);

        Assert.Single(merged);
        Assert.Equal(2, merged[0].Length);
    }
}
