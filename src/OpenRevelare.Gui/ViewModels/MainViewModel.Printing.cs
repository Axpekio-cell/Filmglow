using CommunityToolkit.Mvvm.ComponentModel;
using OpenRevelare.Core;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private int _printerC;
    [ObservableProperty] private int _printerM;
    [ObservableProperty] private int _printerY;
    [ObservableProperty] private int _printerD;
    partial void OnPrinterCChanged(int value) => PrinterChanged(value, v => PrinterC = v);
    partial void OnPrinterMChanged(int value) => PrinterChanged(value, v => PrinterM = v);
    partial void OnPrinterYChanged(int value) => PrinterChanged(value, v => PrinterY = v);
    partial void OnPrinterDChanged(int value) => PrinterChanged(value, v => PrinterD = v);

    private void PrinterChanged(int value, Action<int> set)
    {
        int bounded = Math.Clamp(value, -PrinterLights.Limit, PrinterLights.Limit);
        if (value != bounded) { set(bounded); return; }
        ScheduleRender();
    }

    private void LoadPrinterLights(PrinterLights lights)
    {
        var bounded = lights.Clamp();
        PrinterC = bounded.C;
        PrinterM = bounded.M;
        PrinterY = bounded.Y;
        PrinterD = bounded.D;
    }

    public string PrintToneReadout => Loc.F($"亮度 {ExposureEv:+0.00;-0.00;0.00} EV · 反差 {Contrast:+0.00;-0.00;0.00}");

    public void AdjustPrinterLight(char channel, int delta)
    {
        if (!CanEditPrinting || delta == 0) return;
        int value = channel switch { 'C' => PrinterC, 'M' => PrinterM, 'Y' => PrinterY, 'D' => PrinterD, _ => 0 };
        int next = (int)Math.Clamp((long)value + delta, -PrinterLights.Limit, PrinterLights.Limit);
        if (next == value || channel is not ('C' or 'M' or 'Y' or 'D')) return;
        CommitUndo();
        switch (channel)
        {
            case 'C': PrinterC = next; break;
            case 'M': PrinterM = next; break;
            case 'Y': PrinterY = next; break;
            case 'D': PrinterD = next; break;
        }
        CommitLiveParams(CurrentFrame);
        CommitUndo();
    }

    private bool CanEditPrinting => HasImage && CurrentFrame is not null && _paramsLoaded && !IsBusy && !HasLongTask;

    public void ResetPrinterLights()
    {
        if (!CanEditPrinting || (PrinterC == 0 && PrinterM == 0 && PrinterY == 0 && PrinterD == 0)) return;
        CommitUndo();
        bool old = _suppressRender;
        _suppressRender = true;
        try { LoadPrinterLights(default); }
        finally { _suppressRender = old; }
        MarkEdit();
        CommitUndo();
        ScheduleRender(markEdit: false);
    }

    public void ResetPrintTone()
    {
        if (!CanEditPrinting || (ExposureEv == 0 && Contrast == 0)) return;
        CommitUndo();
        bool old = _suppressRender;
        _suppressRender = true;
        try { ExposureEv = 0; Contrast = 0; }
        finally { _suppressRender = old; }
        MarkEdit();
        CommitUndo();
        ScheduleRender(markEdit: false);
    }
}
