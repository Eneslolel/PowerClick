using System.Runtime.InteropServices;

namespace PowerClick;

internal sealed record PresentationStatus(
    bool Available,
    bool Running,
    int Slide,
    int Total,
    string Notes,
    string Screen,
    string Title)
{
    public static readonly PresentationStatus None = new(false, false, 0, 0, "", "normal", "");
}

/// <summary>
/// Steuert eine laufende PowerPoint-Instanz per COM-Automation (late binding, keine
/// Office-Abhängigkeit zur Build-Zeit). Muss auf einem STA-Thread benutzt werden.
/// Alle Methoden sind fehlertolerant: Wenn etwas nicht klappt, gibt TryExecute false
/// zurück und der Aufrufer weicht auf Tastendrücke aus.
/// </summary>
internal sealed class PowerPointController
{
    private const int ppSlideShowRunning = 1;
    private const int ppSlideShowBlackScreen = 3;
    private const int ppSlideShowWhiteScreen = 4;
    private const int ppSlideShowDone = 5;
    private const int msoPlaceholder = 14;
    private const int ppPlaceholderBody = 2;
    private const int MaxNotesLength = 20_000;

    private static readonly int RPC_E_CALL_REJECTED = unchecked((int)0x80010001);
    private static readonly int RPC_E_SERVERCALL_RETRYLATER = unchecked((int)0x8001010A);

    /// <returns>true, wenn der Befehl über PowerPoint ausgeführt wurde.</returns>
    public bool TryExecute(string command)
    {
        object? app = GetApplication();
        if (app == null) return false;
        try
        {
            return Execute(app, command);
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            Release(app);
        }
    }

    public PresentationStatus ReadStatus()
    {
        object? app = GetApplication();
        if (app == null) return PresentationStatus.None;
        try
        {
            return ReadStatusCore(app);
        }
        catch (Exception)
        {
            return PresentationStatus.None;
        }
        finally
        {
            Release(app);
        }
    }

    private static bool Execute(dynamic app, string command)
    {
        dynamic? show = GetShowWindow(app);

        switch (command)
        {
            case "next":
                if (show == null) return false;
                Retry(() => show.View.Next());
                return true;

            case "prev":
                if (show == null) return false;
                Retry(() => show.View.Previous());
                return true;

            case "end":
                if (show == null) return false;
                Retry(() => show.View.Exit());
                return true;

            case "black":
            case "white":
            {
                if (show == null) return false;
                int target = command == "black" ? ppSlideShowBlackScreen : ppSlideShowWhiteScreen;
                dynamic view = show.View;
                int state = view.State;
                Retry(() => view.State = state == target ? ppSlideShowRunning : target);
                return true;
            }

            case "start":
            {
                if (show != null)
                {
                    Retry(() => show.View.First());
                    return true;
                }
                if ((int)app.Presentations.Count == 0) return false;
                dynamic presentation = app.ActivePresentation;
                Retry(() => presentation.SlideShowSettings.Run());
                return true;
            }

            case "resume":
            {
                if (show != null) return true; // läuft schon
                if ((int)app.Presentations.Count == 0) return false;
                int current = CurrentEditorSlide(app);
                dynamic presentation = app.ActivePresentation;
                dynamic started = null!;
                Retry(() => started = presentation.SlideShowSettings.Run());
                if (current > 1)
                {
                    try { started.View.GotoSlide(current); } catch (Exception) { /* Start hat geklappt */ }
                }
                return true;
            }

            default:
                return false;
        }
    }

    private static PresentationStatus ReadStatusCore(dynamic app)
    {
        dynamic? show = GetShowWindow(app);
        if (show != null)
        {
            dynamic presentation = show.Presentation;
            string title = SafeString(() => (string)presentation.Name);
            int total = presentation.Slides.Count;
            dynamic view = show.View;
            int state = view.State;
            int slide = 0;
            string notes = "";
            if (state != ppSlideShowDone)
            {
                try
                {
                    dynamic current = view.Slide;
                    slide = current.SlideIndex;
                    notes = ReadNotes(current);
                }
                catch (Exception)
                {
                    slide = 0; // z. B. schwarzer Endbildschirm
                }
            }
            string screen = state switch
            {
                ppSlideShowBlackScreen => "black",
                ppSlideShowWhiteScreen => "white",
                _ => "normal",
            };
            return new PresentationStatus(true, true, slide, total, notes, screen, title);
        }

        if ((int)app.Presentations.Count > 0)
        {
            dynamic presentation = app.ActivePresentation;
            string title = SafeString(() => (string)presentation.Name);
            int total = presentation.Slides.Count;
            int slide = CurrentEditorSlide(app);
            return new PresentationStatus(true, false, slide, total, "", "normal", title);
        }

        return new PresentationStatus(true, false, 0, 0, "", "normal", "");
    }

    private static dynamic? GetShowWindow(dynamic app)
    {
        try
        {
            if ((int)app.SlideShowWindows.Count > 0) return app.SlideShowWindows.Item(1);
        }
        catch (Exception)
        {
            // keine Bildschirmpräsentation
        }
        return null;
    }

    private static int CurrentEditorSlide(dynamic app)
    {
        try
        {
            return (int)app.ActiveWindow.View.Slide.SlideIndex;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static string ReadNotes(dynamic slide)
    {
        try
        {
            dynamic shapes = slide.NotesPage.Shapes;
            int count = shapes.Count;
            for (int i = 1; i <= count; i++)
            {
                dynamic shape = shapes.Item(i);
                if ((int)shape.Type != msoPlaceholder) continue;
                if ((int)shape.PlaceholderFormat.Type != ppPlaceholderBody) continue;
                if ((int)shape.HasTextFrame == 0) continue;
                string text = shape.TextFrame.TextRange.Text;
                return Normalize(text);
            }
        }
        catch (Exception)
        {
            // Folie ohne Notizen
        }
        return "";
    }

    private static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\v', '\n').Trim();
        return text.Length > MaxNotesLength ? text[..MaxNotesLength] + " …" : text;
    }

    private static string SafeString(Func<string> get)
    {
        try { return get() ?? ""; } catch (Exception) { return ""; }
    }

    /// <summary>PowerPoint lehnt Aufrufe kurz ab, wenn es beschäftigt ist – dann kurz warten und nochmal.</summary>
    private static void Retry(Action action)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (COMException ex) when (attempt < 5 && (ex.HResult == RPC_E_CALL_REJECTED || ex.HResult == RPC_E_SERVERCALL_RETRYLATER))
            {
                Thread.Sleep(60);
            }
        }
    }

    private static object? GetApplication()
    {
        if (CLSIDFromProgID("PowerPoint.Application", out Guid clsid) != 0) return null; // nicht installiert
        try
        {
            GetActiveObject(ref clsid, IntPtr.Zero, out object app);
            return app;
        }
        catch (Exception)
        {
            return null; // PowerPoint läuft nicht
        }
    }

    private static void Release(object app)
    {
        try { Marshal.FinalReleaseComObject(app); } catch (Exception) { /* egal */ }
        // Zwischenobjekte (Views, Folien, Shapes …) freigeben, damit PowerPoint sich normal beenden lässt.
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    [DllImport("ole32.dll")]
    private static extern int CLSIDFromProgID([MarshalAs(UnmanagedType.LPWStr)] string progId, out Guid clsid);

    [DllImport("oleaut32.dll", PreserveSig = false)]
    private static extern void GetActiveObject(ref Guid rclsid, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);
}
