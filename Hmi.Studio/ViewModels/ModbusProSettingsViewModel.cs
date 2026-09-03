using CommunityToolkit.Mvvm.ComponentModel;
using Hmi.Core;

namespace Hmi.Studio.ViewModels;

/// <summary>SHModbusPro 设置 ViewModel —— 编辑 Enabled(开放端口)/Port/Station</summary>
public partial class ModbusProSettingsViewModel : ObservableObject
{
    [ObservableProperty] private bool _enabled = true;
    [ObservableProperty] private string _port = "502";
    [ObservableProperty] private string _station = "1";

    /// <summary>从 ModbusProSettings 加载值（null 时用默认）</summary>
    public void LoadFrom(ModbusProSettings? settings)
    {
        if (settings == null) return;
        Enabled = settings.Enabled;
        Port = settings.Port.ToString();
        Station = settings.Station.ToString();
    }

    /// <summary>构建 ModbusProSettings</summary>
    public ModbusProSettings BuildSettings()
    {
        int port = int.TryParse(Port, out var p) && p is > 0 and < 65536 ? p : 502;
        byte station = byte.TryParse(Station, out var st) ? st : (byte)1;
        return new ModbusProSettings
        {
            Enabled = Enabled,
            Port = port,
            Station = station
        };
    }
}
