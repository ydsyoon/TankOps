namespace TankOps.Worker.Field;

/// <summary>현장 장비 주소(IF-10~12). Enabled=false 면 현장 어댑터를 띄우지 않는다.</summary>
public sealed class FieldOptions
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = "localhost";
    public int AtgPort { get; set; } = 5020;
    public int BayPort { get; set; } = 5021;
    public int ScalePort { get; set; } = 5030;
    public TimeSpan AtgInterval { get; set; } = TimeSpan.FromSeconds(5);
    public TimeSpan BayInterval { get; set; } = TimeSpan.FromSeconds(1);
}
