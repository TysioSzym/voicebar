using System.Globalization;

namespace VoiceBar;

/// <summary>UI texts: Polish when Windows is in Polish, English otherwise.</summary>
internal static class Strings
{
    private static readonly bool Pl = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pl";
    private static string T(string en, string pl) => Pl ? pl : en;

    public static string Settings => T("Settings", "Ustawienia");
    public static string Reconnect => T("Reconnect to Discord", "Połącz ponownie z Discordem");
    public static string Uninstall => T("Uninstall…", "Odinstaluj…");
    public static string Exit => T("Exit", "Zamknij");
    public static string Save => T("Save", "Zapisz");
    public static string Cancel => T("Cancel", "Anuluj");

    public static string AlreadyRunning => T("VoiceBar is already running (see the notification area).",
                                             "VoiceBar już działa (ikona w obszarze powiadomień).");

    public static string SafeMode => T(
        "The taskbar widget stopped responding, so VoiceBar turned it off. You can turn it back on in Settings.",
        "Widżet na pasku zadań przestał odpowiadać, więc VoiceBar go wyłączył. Możesz go włączyć w ustawieniach.");

    public static string UninstallConfirm => T(
        "This removes VoiceBar from Windows startup and deletes its settings and saved Discord sign-in, then closes the app.\n\nAfterwards delete VoiceBar.exe yourself. You can also remove the app in Discord: User Settings → Authorized Apps.\n\nContinue?",
        "To usunie VoiceBar z autostartu Windows oraz skasuje jego ustawienia i zapisane logowanie do Discorda, a potem zamknie program.\n\nPotem usuń sam plik VoiceBar.exe. Aplikację możesz też usunąć w Discordzie: Ustawienia użytkownika → Autoryzowane aplikacje.\n\nKontynuować?");

    // Settings window
    public static string DiscordGroup => "Discord";
    public static string ClientId => T("Application ID (Client ID)", "ID aplikacji (Client ID)");
    public static string ClientSecret => T("Client Secret (optional)", "Client Secret (opcjonalnie)");
    public static string Connect => T("Connect", "Połącz");
    public static string SetupHelp => T("How to set up", "Jak skonfigurować");
    public static string TaskbarGroup => T("Taskbar", "Pasek zadań");
    public static string ShowOnTaskbar => T("Show on the taskbar", "Pokazuj na pasku zadań");
    public static string Side => T("Side", "Strona");
    public static string Right => T("Right (next to the clock)", "Prawa (obok zegara)");
    public static string Left => T("Left", "Lewa");
    public static string Distance => T("Distance (px)", "Odstęp (px)");
    public static string IconSize => T("Icon size (px)", "Wielkość ikon (px)");
    public static string OverlayGroup => T("Full-screen games", "Gry na pełnym ekranie");
    public static string ShowOverlay => T("Show icons over full-screen apps", "Pokazuj ikony nad aplikacjami na pełnym ekranie");
    public static string Position => T("Position", "Położenie");
    public static string ResetPosition => T("Reset (top right)", "Przywróć (prawy górny róg)");
    public static string DragHint => T(
        "While this window is open, the icon is shown on the screen. Drag it with the mouse to where you want it.",
        "Dopóki to okno jest otwarte, ikonka jest widoczna na ekranie. Przeciągnij ją myszką w wybrane miejsce.");
    public static string ExclusiveHint => T(
        "Games in exclusive \"Fullscreen\" mode hide all other windows. Choose \"Fullscreen windowed\" (borderless) in the game's video settings.",
        "Gry w trybie wyłącznego „Pełnego ekranu” ukrywają wszystkie inne okna. Wybierz w ustawieniach grafiki gry „Pełny ekran w oknie” (bez ramki).");
    public static string ExclusiveNotice => T(
        "This game runs in exclusive full-screen mode, so Windows does not let VoiceBar show its icons. Switch the game to \"Fullscreen windowed\" (in CS2: Settings → Video → Display mode).",
        "Ta gra działa w trybie wyłącznego pełnego ekranu, więc Windows nie pozwala VoiceBar pokazać ikonek. Ustaw w grze „Pełny ekran w oknie” (w CS2: Ustawienia → Wideo → Tryb wyświetlania).");
    public static string Autostart => T("Start with Windows", "Uruchamiaj razem z Windows");

    // Status
    public static string Status(DiscordStatus s) => s.State switch
    {
        ConnectionState.NotConfigured => T("Enter the Application ID and press Connect.", "Wpisz ID aplikacji i naciśnij Połącz."),
        ConnectionState.DiscordNotRunning => T("Discord is not running.", "Discord nie jest uruchomiony."),
        ConnectionState.NeedsAuthorization => T("Press Connect and accept in Discord.", "Naciśnij Połącz i zaakceptuj w Discordzie."),
        ConnectionState.Authorizing => T("Accept the request in the Discord window…", "Zaakceptuj prośbę w oknie Discorda…"),
        ConnectionState.Connected => T("Connected.", "Połączono."),
        _ => T("Error: ", "Błąd: ") + s.Detail,
    };

    public static string NeedPermissions => T(
        "Click here and accept in Discord to show the camera and screen share icons.",
        "Kliknij tutaj i zaakceptuj w Discordzie, aby pokazywać ikonki kamery i udostępniania ekranu.");

    public static string Tooltip(Indicators i, DiscordStatus s) => s.State != ConnectionState.Connected
        ? "VoiceBar – " + Status(s)
        : "VoiceBar – " + (i.Deafened ? T("sound off", "dźwięk wyłączony") : i.Muted ? T("microphone muted", "mikrofon wyciszony") : T("microphone on", "mikrofon włączony"))
          + (i.Camera ? T(", camera on", ", kamera włączona") : "")
          + (i.Screen ? T(", sharing screen", ", udostępnia ekran") : "");
}
