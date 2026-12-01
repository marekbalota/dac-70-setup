using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DAC70Setup.Core.Models.Values;

namespace DAC70Setup.BL.Models;

public partial class Configuration : ObservableObject
{
    public Configuration(string name, DateTime created) : this(Guid.NewGuid(), name, created)
    {
    }

    public Configuration(Guid id, string name, DateTime created)
    {
        Id = id;
        Name = name;
        Created = created;
    }

    public Guid Id { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    public DateTime Created { get; }

    /// <summary>
    /// The configuration the user works with, the one shown on the selected configuration page.
    /// </summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }

    /// <summary>
    /// The row highlighted in the configuration list.
    /// </summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public ObservableCollection<Dac70SettingValue> Settings { get; } = new ObservableCollection<Dac70SettingValue>();
}
