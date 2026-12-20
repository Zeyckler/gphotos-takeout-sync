using System.ComponentModel;
using GPhotosSyncer.App.Localization;

namespace GPhotosSyncer.App.ViewModels;

/// <summary>ComboBox option whose displayed label refreshes live when the app language changes.</summary>
public sealed class LocalizedOption(string key) : INotifyPropertyChanged
{
    static readonly PropertyChangedEventArgs LabelChangedArgs = new(nameof(Label));

    public string Label => Localizer.Instance[key];

    public void Refresh() => PropertyChanged?.Invoke(this, LabelChangedArgs);

    public event PropertyChangedEventHandler? PropertyChanged;
}
