using Hmi.Core;

namespace Hmi.PlcBench;

/// <summary>单步探测结果</summary>
internal sealed record ProbeStep(string Name, bool Passed, string Evidence);

/// <summary>
/// 端点能力探针：逐层取证 —— TCP 可达 → 建连 → 字区读（单点/块）→ 位区读（单点/块）→ 写回环。
/// 任一步失败都能指出断在哪一层，而不是笼统报"连不上"。
/// </summary>
internal static class EndpointProbe
{
    public static async Task<(bool Ok, List<ProbeStep> Steps)> RunAsync(
        IDeviceDriver driver, bool readOnly, string wordAddress, string bitAddress)
    {
        var steps = new List<ProbeStep>();

        // 1. 建连
        await driver.ConnectAsync().ConfigureAwait(false);
        steps.Add(new ProbeStep(
            "建连",
            driver.IsConnected,
            driver.IsConnected ? "Connected" : driver.LastError ?? "unknown"));
        if (!driver.IsConnected)
            return (false, steps);

        // 2. 字区单点读（D0/D1、西门子 MW0/MW2 等）
        var secondWord = NextWord(wordAddress);
        var dSingles = await driver.ReadBatchAsync(new[]
        {
            new TagRef(wordAddress, wordAddress, DataType.Int16),
            new TagRef(secondWord, secondWord, DataType.Int16),
        }).ConfigureAwait(false);
        steps.Add(new ProbeStep($"字区单点读 {wordAddress}/{secondWord}", AllGood(dSingles), Describe(dSingles)));

        // 3. 字区块读（起 10 字，走引擎合并后的 Raw 块读路径）
        var dBlock = await driver.ReadBatchAsync(new[] { new TagRef(wordAddress, wordAddress, DataType.Raw, 10) })
            .ConfigureAwait(false);
        bool dBlockOk = dBlock[0].Quality == Quality.Good && dBlock[0].Raw is byte[] db && db.Length == 20;
        steps.Add(new ProbeStep(
            $"字区块读 {wordAddress} × 10",
            dBlockOk,
            dBlock[0].Raw is byte[] bytes
                ? $"{bytes.Length} 字节，首字按 {driver.Capabilities.WordOrder} 解码 {(bytes.Length >= 2 ? RawWordCodec.ToInt16(bytes, 0, driver.Capabilities.WordOrder).ToString() : "-")}"
                : dBlock[0].Quality.ToString()));

        // 4. 位区单点读（M0/M1、西门子 MX0.0 等）
        var (bit0, bit1) = (bitAddress, NextBit(bitAddress));
        var mSingles = await driver.ReadBatchAsync(new[]
        {
            new TagRef(bit0, bit0, DataType.Bool),
            new TagRef(bit1, bit1, DataType.Bool),
        }).ConfigureAwait(false);
        steps.Add(new ProbeStep($"位区单点读 {bit0}/{bit1}", AllGood(mSingles), Describe(mSingles)));

        // 5. 位区块读（起 4 点，走引擎合并后的 Bool 块读路径）
        var mBlock = await driver.ReadBatchAsync(new[] { new TagRef(bit0, bit0, DataType.Bool, 4) })
            .ConfigureAwait(false);
        bool mBlockOk = mBlock[0].Quality == Quality.Good && mBlock[0].Raw is bool[] mb && mb.Length == 4;
        steps.Add(new ProbeStep(
            $"位区块读 {bit0} × 4",
            mBlockOk,
            mBlock[0].Raw is bool[] bits ? string.Join(',', bits.Select(b => b ? '1' : '0')) : mBlock[0].Quality.ToString()));

        // 6/7. 写回环：读原值 → 写 → 读回比对 → 还原
        if (readOnly)
        {
            steps.Add(new ProbeStep($"写回环 {wordAddress}", true, "已跳过（--readonly）"));
            steps.Add(new ProbeStep($"写回环 {bit0}", true, "已跳过（--readonly）"));
            return (steps.All(s => s.Passed), steps);
        }

        steps.Add(await WriteRoundTripAsync(driver, wordAddress, DataType.Int16, (short)1234).ConfigureAwait(false));
        steps.Add(await WriteRoundTripAsync(driver, bit0, DataType.Bool, true).ConfigureAwait(false));

        return (steps.All(s => s.Passed), steps);
    }

    /// <summary>相邻字地址：D100 → D101；西门子的 MW 是字节偏移，MW100 → MW102。</summary>
    private static string NextWord(string address)
    {
        int step = address.StartsWith("MW", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        var digits = new string(address.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        return digits.Length == 0 ? address : address[..^digits.Length] + (int.Parse(digits) + step);
    }

    /// <summary>相邻位地址（M0 → M1、MX0.0 → MX0.1）。</summary>
    private static string NextBit(string address)
    {
        var digits = new string(address.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        return digits.Length == 0 ? address : address[..^digits.Length] + (int.Parse(digits) + 1);
    }

    private static async Task<ProbeStep> WriteRoundTripAsync(IDeviceDriver driver, string address, DataType type, object newValue)
    {
        var original = (await driver.ReadBatchAsync(new[] { new TagRef(address, address, type) }).ConfigureAwait(false))[0];
        if (original.Quality != Quality.Good)
            return new ProbeStep($"写回环 {address}", false, $"读原值失败：{original.Quality}");

        var writeOk = await driver.WriteAsync(address, newValue, type).ConfigureAwait(false);
        var readBack = (await driver.ReadBatchAsync(new[] { new TagRef(address, address, type) }).ConfigureAwait(false))[0];

        // 交叉校验（关键）：类型化读写用的是同一套换算，字序整体反了也会"自洽地"读回相等——
        // 光看类型化回环发现不了。字类型再用原始块读按驱动声明的字序解一次，口径不一致立刻现形。
        var (rawAgrees, rawNote) = await CrossCheckWordsAsync(driver, address, type, newValue).ConfigureAwait(false);

        var restoreOk = await driver.WriteAsync(address, original.Raw!, type).ConfigureAwait(false);

        bool passed = writeOk && readBack.Quality == Quality.Good && Equals(readBack.Raw, newValue) && restoreOk && rawAgrees;
        return new ProbeStep(
            $"写回环 {address}",
            passed,
            $"原值 {Format(original.Raw)} → 写 {Format(newValue)}（{(writeOk ? "OK" : "失败")}）→ 读回 {Format(readBack.Raw)}{rawNote} → 还原 {(restoreOk ? "OK" : "失败")}");
    }

    /// <summary>字类型用原始块读交叉校验字序；位类型无字序可言，直接通过。</summary>
    private static async Task<(bool Ok, string Note)> CrossCheckWordsAsync(
        IDeviceDriver driver, string address, DataType type, object written)
    {
        if (type != DataType.Int16 && type != DataType.UInt16) return (true, "");

        var raw = (await driver.ReadBatchAsync(new[] { new TagRef(address, address, DataType.Raw, 1) }).ConfigureAwait(false))[0];
        if (raw.Raw is not byte[] bytes || bytes.Length < 2)
            return (false, $"，原始块读失败（{raw.Quality}）");

        var order = driver.Capabilities.WordOrder;
        short decoded = RawWordCodec.ToInt16(bytes, 0, order);
        return (decoded == Convert.ToInt16(written), $"，原始块读按 {order} 解码 {decoded}");
    }

    private static bool AllGood(TagValue[] values) => values.All(v => v.Quality == Quality.Good);

    private static string Describe(TagValue[] values)
        => string.Join(", ", values.Select(v => $"{v.TagId}={Format(v.Raw)}({v.Quality})"));

    private static string Format(object? value) => value switch
    {
        null => "null",
        bool b => b ? "true" : "false",
        _ => value.ToString() ?? "?"
    };
}
