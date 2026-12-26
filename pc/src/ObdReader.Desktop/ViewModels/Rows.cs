namespace ObdReader.Desktop.ViewModels;

public sealed record ProtocolOption(int Number, string Name)
{
    // Lo que leen UI Automation y los lectores de pantalla.
    public override string ToString() => Name;
}

public sealed record DtcRow(string Code, string Kind, string Ecu, string Description);

public sealed record MonitorRow(string Name, string Available, string State);

public sealed record FreezeRow(string Name, string Value, string Unit);

public sealed class LivePidRow : ViewModelBase
{
    private bool _selected;
    private string _value = string.Empty;
    private string _unit = string.Empty;
    private string _ecu = string.Empty;
    private string _updated = string.Empty;

    public LivePidRow(int pid, string name)
    {
        Pid = pid;
        Name = name;
    }

    public int Pid { get; }

    public string PidHex => $"01 {Pid:X2}";

    public string Name { get; }

    public bool Selected
    {
        get => _selected;
        set => SetField(ref _selected, value);
    }

    public string Value
    {
        get => _value;
        set => SetField(ref _value, value);
    }

    public string Unit
    {
        get => _unit;
        set => SetField(ref _unit, value);
    }

    public string Ecu
    {
        get => _ecu;
        set => SetField(ref _ecu, value);
    }

    public string Updated
    {
        get => _updated;
        set => SetField(ref _updated, value);
    }
}
