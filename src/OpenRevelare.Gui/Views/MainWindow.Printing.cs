using Avalonia.Controls;
using Avalonia.Interactivity;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    private void OnPrinterLightClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string { Length: 2 } tag })
            Vm?.AdjustPrinterLight(tag[0], tag[1] == '+' ? 1 : -1);
        e.Handled = true;
    }
    private void OnResetPrinterLightsClick(object? sender, RoutedEventArgs e)
    { Vm?.ResetPrinterLights(); e.Handled = true; }
    private void OnResetPrintToneClick(object? sender, RoutedEventArgs e)
    { Vm?.ResetPrintTone(); e.Handled = true; }
}
