using System.Buffers.Binary;
using System.Text;

namespace TankOps.Domain.Field;

/// <summary>ATG 한 탱크의 값(IF-10).</summary>
public readonly record struct AtgReading(int TankNo, int LevelMm, decimal TemperatureC, int WaterMm, int StatusBits, long Counter);

/// <summary>Bay 명령(IF-11, TankOps → 제어기).</summary>
public readonly record struct BayCommandFrame(uint PresetL, ushort Command, string BatchId, ushort TankNo);

/// <summary>Bay 상태(IF-11, 제어기 → TankOps).</summary>
public readonly record struct BayStatusFrame(ushort State, uint GovL, decimal TemperatureC, decimal Density15, string CompletedBatchId);

/// <summary>
/// 현장 레지스터 맵(docs/interface-spec.md §3.1·3.2)의 바이트 인코딩. Modbus 레지스터는 16비트 빅엔디언,
/// 32비트 값은 상위 워드 먼저(Big-endian word order). 시뮬레이터와 어댑터가 같은 코드를 써서 맵이 어긋나지 않게 한다.
/// </summary>
public static class RegisterMap
{
    public const int AtgUnit = 1;
    public const int AtgRegistersPerTank = 10;
    public const int BayStatusStart = 100;
    public const int BayStatusCount = 13;
    public const int BayCommandCount = 12;

    public const ushort BayIdle = 0, BayLoading = 1, BayCompleted = 2, BayEmergencyStop = 3, BayError = 4;
    public const ushort CmdStart = 1, CmdStop = 2, CmdReset = 3;

    public static void WriteAtg(Span<byte> registers, AtgReading r)
    {
        var o = (r.TankNo - 1) * AtgRegistersPerTank * 2;
        var s = registers.Slice(o, AtgRegistersPerTank * 2);
        BinaryPrimitives.WriteUInt32BigEndian(s, (uint)r.LevelMm);
        BinaryPrimitives.WriteInt16BigEndian(s[4..], (short)Math.Round(r.TemperatureC * 10m, MidpointRounding.AwayFromZero));
        BinaryPrimitives.WriteUInt16BigEndian(s[6..], (ushort)r.WaterMm);
        BinaryPrimitives.WriteUInt16BigEndian(s[8..], (ushort)r.StatusBits);
        BinaryPrimitives.WriteUInt32BigEndian(s[10..], (uint)(r.Counter & 0xFFFF_FFFF));
    }

    public static AtgReading ReadAtg(ReadOnlySpan<byte> registers, int tankNo)
    {
        var s = registers.Slice((tankNo - 1) * AtgRegistersPerTank * 2, AtgRegistersPerTank * 2);
        return new AtgReading(
            tankNo,
            (int)BinaryPrimitives.ReadUInt32BigEndian(s),
            BinaryPrimitives.ReadInt16BigEndian(s[4..]) / 10m,
            BinaryPrimitives.ReadUInt16BigEndian(s[6..]),
            BinaryPrimitives.ReadUInt16BigEndian(s[8..]),
            BinaryPrimitives.ReadUInt32BigEndian(s[10..]));
    }

    /// <summary>Holding 0~11: 프리셋(0~1), 명령(2), BatchId(3~10), 출하 탱크 번호(11).</summary>
    public static byte[] EncodeBayCommand(BayCommandFrame c)
    {
        var b = new byte[BayCommandCount * 2];
        BinaryPrimitives.WriteUInt32BigEndian(b, c.PresetL);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(4), c.Command);
        WriteAscii(b.AsSpan(6, 16), c.BatchId);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(22), c.TankNo);
        return b;
    }

    public static BayCommandFrame DecodeBayCommand(ReadOnlySpan<byte> holding) => new(
        BinaryPrimitives.ReadUInt32BigEndian(holding),
        BinaryPrimitives.ReadUInt16BigEndian(holding[4..]),
        ReadAscii(holding.Slice(6, 16)),
        BinaryPrimitives.ReadUInt16BigEndian(holding[22..]));

    /// <summary>Input 100~112: 상태, 누적 GOV, 평균 온도, 밀도, 완료 BatchId. <paramref name="input"/> 는 100번부터의 바이트.</summary>
    public static void WriteBayStatus(Span<byte> input, BayStatusFrame f)
    {
        BinaryPrimitives.WriteUInt16BigEndian(input, f.State);
        BinaryPrimitives.WriteUInt32BigEndian(input[2..], f.GovL);
        BinaryPrimitives.WriteInt16BigEndian(input[6..], (short)Math.Round(f.TemperatureC * 10m, MidpointRounding.AwayFromZero));
        BinaryPrimitives.WriteUInt16BigEndian(input[8..], (ushort)Math.Round(f.Density15 * 10m, MidpointRounding.AwayFromZero));
        WriteAscii(input.Slice(10, 16), f.CompletedBatchId);
    }

    public static BayStatusFrame ReadBayStatus(ReadOnlySpan<byte> input) => new(
        BinaryPrimitives.ReadUInt16BigEndian(input),
        BinaryPrimitives.ReadUInt32BigEndian(input[2..]),
        BinaryPrimitives.ReadInt16BigEndian(input[6..]) / 10m,
        BinaryPrimitives.ReadUInt16BigEndian(input[8..]) / 10m,
        ReadAscii(input.Slice(10, 16)));

    private static void WriteAscii(Span<byte> target, string value)
    {
        target.Clear();
        Encoding.ASCII.GetBytes(value.Length > target.Length ? value[..target.Length] : value, target);
    }

    private static string ReadAscii(ReadOnlySpan<byte> source) => Encoding.ASCII.GetString(source).TrimEnd('\0', ' ');
}
