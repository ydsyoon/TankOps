using TankOps.Domain.Field;

namespace TankOps.Domain.Tests;

/// <summary>현장 레지스터 맵(IF-10·11): 시뮬레이터가 쓴 값을 어댑터가 그대로 읽는지(빅엔디언, 워드 순서, 음수 온도).</summary>
public class RegisterMapTests
{
    [Fact]
    public void ATG_여러_탱크_값이_자기_주소에서_그대로_읽힌다()
    {
        var buffer = new byte[3 * RegisterMap.AtgRegistersPerTank * 2];
        var t2 = new AtgReading(2, 17_982, -3.4m, 12, 0b01, 4_000_000_123L);
        RegisterMap.WriteAtg(buffer, new AtgReading(1, 100, 15.0m, 0, 1, 1));
        RegisterMap.WriteAtg(buffer, t2);
        RegisterMap.WriteAtg(buffer, new AtgReading(3, 19_999, 45.6m, 0, 1, 7));

        RegisterMap.ReadAtg(buffer, 2).ShouldBe(t2);
        RegisterMap.ReadAtg(buffer, 3).LevelMm.ShouldBe(19_999);
        RegisterMap.ReadAtg(buffer, 1).ShouldBe(new AtgReading(1, 100, 15.0m, 0, 1, 1)); // 이웃 탱크 쓰기가 덮어쓰지 않는다
    }

    [Fact]
    public void Bay_명령은_12개_레지스터이며_명령_레지스터는_2번이다()
    {
        var frame = new BayCommandFrame(29_600, RegisterMap.CmdStart, "B20261221-0001", 3);
        var bytes = RegisterMap.EncodeBayCommand(frame);

        bytes.Length.ShouldBe(RegisterMap.BayCommandCount * 2);
        (bytes[4], bytes[5]).ShouldBe(((byte)0, (byte)RegisterMap.CmdStart));
        RegisterMap.DecodeBayCommand(bytes).ShouldBe(frame);
    }

    [Fact]
    public void Bay_상태는_100번부터_13개_레지스터로_왕복된다()
    {
        var status = new BayStatusFrame(RegisterMap.BayCompleted, 29_725, 21.3m, 845.0m, "B20261221-0001");
        var bytes = new byte[RegisterMap.BayStatusCount * 2];
        RegisterMap.WriteBayStatus(bytes, status);
        RegisterMap.ReadBayStatus(bytes).ShouldBe(status);
    }

    [Fact]
    public void BatchId가_16자를_넘으면_잘린다()
    {
        var bytes = RegisterMap.EncodeBayCommand(new BayCommandFrame(1, 0, new string('A', 20), 1));
        RegisterMap.DecodeBayCommand(bytes).BatchId.Length.ShouldBe(16);
    }
}
