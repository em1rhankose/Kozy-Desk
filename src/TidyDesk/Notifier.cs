using System;
using System.Runtime.CompilerServices;

namespace TidyDesk;

/// <summary>
/// Otomatik toplamadan sonra sağ altta kısa bir bildirim gösterir. Bildirime tıklanırsa verilen iş
/// (geri alma) yapılır. Program bildirim kapanana ya da en fazla ~20 saniye bekler, sonra çıkar.
/// Windows 10/11 tepsi balonlarını normal bildirim olarak gösterir.
/// </summary>
internal static class Notifier
{
    // WinForms yalnızca bildirim gerektiğinde yüklensin; tek tık hızlı kalsın.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ShowAndWait(string title, string text, Action onClick)
    {
        using var icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location),
            Text = "Kozy Desk",
            Visible = true,
        };
        using var timer = new System.Windows.Forms.Timer { Interval = 20000 };
        var clicked = false;
        icon.BalloonTipClicked += (_, _) =>
        {
            if (clicked)
                return;
            clicked = true;
            // Sessiz çalışılıyor: geri alma bir sebeple olmazsa hata penceresi açılmaz, kayda yazılır.
            try { onClick(); }
            catch (Exception ex) { AutoLog.Write(Program.DataDir, "undo", 0, 1, ex.Message); }
            System.Windows.Forms.Application.ExitThread();
        };
        icon.BalloonTipClosed += (_, _) => { if (!clicked) System.Windows.Forms.Application.ExitThread(); };
        timer.Tick += (_, _) => System.Windows.Forms.Application.ExitThread();
        timer.Start();
        icon.ShowBalloonTip(10000, title, text, System.Windows.Forms.ToolTipIcon.None);
        System.Windows.Forms.Application.Run();
        icon.Visible = false;
    }
}
