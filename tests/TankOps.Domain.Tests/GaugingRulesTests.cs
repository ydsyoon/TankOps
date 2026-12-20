using TankOps.Domain.Common;
using TankOps.Domain.Gauging;
using TankOps.Domain.MasterData;
using static TankOps.Domain.Tests.TestData;

namespace TankOps.Domain.Tests;

/// <summary>
/// VCF·검정표·계측 환산(설계서 §6). 기대값은 같은 식을 Python(math.exp, 배정밀도)으로 독립 계산한 값이다.
/// 정식 표준(API MPMS 11.1) 예제값 대조는 docs/adr/0006 의 남은 과제로 둔다.
/// </summary>
public class GaugingRulesTests
{
    private static Density15 D(decimal v) => new(v);

    private static Temperature T(decimal v) => new(v);

    private static decimal Dec(string s) => decimal.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void VCF_기준온도_15도에서는_1이다()
    {
        VcfCalculator.Calculate(VcfGroup.FuelOil, D(845.0m), T(15.0m)).Value.ShouldBe(1.00000m);
    }

    [Theory]
    [InlineData(VcfGroup.FuelOil, "845.0", "25.0", "0.99161")]
    [InlineData(VcfGroup.FuelOil, "845.0", "5.0", "1.00835")]
    [InlineData(VcfGroup.Gasoline, "735.0", "30.0", "0.98133")]
    [InlineData(VcfGroup.JetFuel, "800.0", "20.0", "0.99535")]
    [InlineData(VcfGroup.TransitionZone, "780.0", "22.5", "0.99216")]
    public void VCF_제품군별_계산값이_독립계산과_5자리까지_같다(VcfGroup group, string density, string temp, string expected)
    {
        VcfCalculator.Calculate(group, D(Dec(density)), T(Dec(temp))).Value.ShouldBe(Dec(expected));
    }

    [Fact]
    public void VCF_중간값_알파는_K0_K1_식과_같다()
    {
        VcfCalculator.Alpha(VcfGroup.FuelOil, D(845.0m)).ShouldBe(0.0008372376317355836, 1e-15);
        VcfCalculator.Alpha(VcfGroup.Gasoline, D(735.0m)).ShouldBe(0.0012382633162108382, 1e-15);
    }

    [Fact]
    public void BR15_제품군_적용범위_밖_밀도는_환산하지_않는다()
    {
        var ex = Should.Throw<DomainException>(() => VcfCalculator.Calculate(VcfGroup.FuelOil, D(834.2m), T(20m)));
        ex.Code.ShouldBe("BR-15");
        VcfCalculator.SuggestRefinedGroup(D(834.2m)).ShouldBe(VcfGroup.JetFuel);
    }

    [Fact]
    public void BR15_환산범위_밖_온도는_환산하지_않는다()
    {
        Should.Throw<DomainException>(() => VcfCalculator.Calculate(VcfGroup.FuelOil, D(845m), T(-20m))).Code.ShouldBe("BR-15");
        Should.Throw<DomainException>(() => new Temperature(151m)).Code.ShouldBe("BR-15");
    }

    private static StrappingTable Table() =>
        StrappingTable.Create(0, 1, Today, [(0, 0m), (50, 4_000m), (100, 10_000m), (1_000, 100_000m)]);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(50, 4000)]
    [InlineData(75, 7000)]
    [InlineData(550, 55000)]
    [InlineData(1000, 100000)]
    public void 검정표_경계값과_사이값은_선형보간한다(int level, decimal expected)
    {
        Table().VolumeAt(level).ShouldBe(expected);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public void BR15_검정표_범위밖_액위는_환산하지_않는다(int level)
    {
        Should.Throw<DomainException>(() => Table().VolumeAt(level)).Code.ShouldBe("BR-15");
    }

    [Fact]
    public void 검정표는_액위와_체적이_모두_증가해야_한다()
    {
        Should.Throw<DomainException>(() => StrappingTable.Create(0, 1, Today, [(0, 0m), (100, 500m), (200, 400m)]));
    }

    [Fact]
    public void 검정표_역변환은_보간값을_되돌린다()
    {
        Table().LevelFor(55_000m).ShouldBe(550);
    }

    [Fact]
    public void BR06_계측_환산은_마지막에_한번만_반올림한다()
    {
        var product = Diesel();
        var tank = Tank(capacity: 100_000m);
        var table = Table();

        var g = TankGauging.Measure(tank, product, table, levelMm: 555, waterMm: 75, T(25.0m), D(845.0m),
            GaugeSource.Manual, GaugePurpose.Routine, Today, Now, "op1");

        g.Tov.Liters.ShouldBe(55_500m);
        g.FreeWater.Liters.ShouldBe(7_000m);
        g.Gov.Liters.ShouldBe(48_500m);
        g.Vcf.ShouldBe(0.99161m);
        // GSV = 48,500 × 0.99161 = 48,093.085 → 48,093
        g.Gsv.Liters.ShouldBe(48_093m);
        // 질량 = 48,093.085 × (845.0 − 1.1) / 1000 = 40,585.75... → 40,586 (반올림 전 GSV 로 계산)
        g.MassAir.Kilograms.ShouldBe(RoundingPolicy.Quantity(48_500m * 0.99161m * 843.9m / 1000m));
    }
}
