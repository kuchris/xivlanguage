using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Network;
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace XivLanguage;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; }
    public int? ReportedLanguage { get; set; }
}

public sealed unsafe class Plugin : IDalamudPlugin
{
    private const string Command = "/xivlang";
    private const string LanguageLetters = "JEDF";

    // NetworkModuleProxy::SetLanguage, called by EnvironmentManager::SetLanguage.
    private const string SetLanguageSignature =
        "40 53 48 83 EC 20 48 8B 59 08 48 85 DB 74 19 8B 12 48 8D 4C 24 30 E8 ?? ?? ?? ?? " +
        "48 8D 54 24 30 48 8B CB E8 ?? ?? ?? ?? B0 01 48 83 C4 20 5B C3";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly IChatGui chat;
    private readonly IClientState clientState;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly Configuration configuration;
    private readonly delegate* unmanaged<NetworkModuleProxy*, int*, byte> setLanguage;
    private readonly WindowSystem windowSystem = new("XivLanguage");
    private readonly LanguageWindow languageWindow;

    private bool disposed;
    private bool hasOverride;
    private string? changeMessage;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commands,
        IChatGui chat,
        IClientState clientState,
        IFramework framework,
        IPluginLog log,
        ISigScanner scanner)
    {
        this.pluginInterface = pluginInterface;
        this.commands = commands;
        this.chat = chat;
        this.clientState = clientState;
        this.framework = framework;
        this.log = log;
        configuration = (pluginInterface.GetPluginConfig() as Configuration) ?? new Configuration();
        if (configuration.ReportedLanguage is < 0 or >= 4)
            configuration.ReportedLanguage = null;
        languageWindow = new LanguageWindow(this);

        var matches = scanner.ScanAllText(SetLanguageSignature);
        if (matches.Length == 1)
            setLanguage = (delegate* unmanaged<NetworkModuleProxy*, int*, byte>)matches[0];
        else
            log.Warning("Expected one NetworkModuleProxy::SetLanguage match, found {Count}.", matches.Length);

        if (!commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Use ui to open the language window, j|e|d|f|off to change the setting, or status to check it.",
        }))
        {
            throw new InvalidOperationException($"{Command} is already registered.");
        }

        windowSystem.AddWindow(languageWindow);
        pluginInterface.UiBuilder.Draw += windowSystem.Draw;
        pluginInterface.UiBuilder.OpenMainUi += OpenLanguageWindow;
        pluginInterface.UiBuilder.OpenConfigUi += OpenLanguageWindow;
        clientState.Login += ApplySavedPreference;
        _ = framework.RunOnFrameworkThread(ApplySavedPreference);
    }

    public void Dispose()
    {
        disposed = true;
        commands.RemoveHandler(Command);
        clientState.Login -= ApplySavedPreference;
        pluginInterface.UiBuilder.OpenConfigUi -= OpenLanguageWindow;
        pluginInterface.UiBuilder.OpenMainUi -= OpenLanguageWindow;
        pluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        windowSystem.RemoveWindow(languageWindow);

        // Dalamud disposes synchronously on the framework thread unless CanUnloadAsync is enabled.
        if (hasOverride && !framework.IsFrameworkUnloading && !TrySetLanguage((int)clientState.ClientLanguage))
            log.Warning("Could not restore the client language on unload.");
    }

    private void OnCommand(string command, string arguments)
    {
        var option = arguments.Trim().ToLowerInvariant();
        _ = framework.RunOnFrameworkThread(() => HandleCommand(option));
    }

    private void OpenLanguageWindow()
    {
        languageWindow.IsOpen = true;
        languageWindow.BringToFront();
    }

    private void HandleCommand(string option)
    {
        if (disposed)
            return;

        if (option == "ui")
        {
            OpenLanguageWindow();
            return;
        }

        if (option is "" or "status")
        {
            var choice = configuration.ReportedLanguage is int language ? LanguageLetters[language].ToString() : "off";
            chat.Print($"[XivLanguage] Saved preference is {choice}. Use {Command} ui or {Command} j|e|d|f|off.");
            return;
        }

        int? requested = option switch
        {
            "j" => 0,
            "e" => 1,
            "d" => 2,
            "f" => 3,
            _ => null,
        };

        if (requested is null && option != "off")
        {
            chat.PrintError($"[XivLanguage] Use {Command} ui|j|e|d|f|off|status.");
            return;
        }

        ChangeLanguage(requested);
    }

    private void ChangeLanguage(int? requested)
    {
        if (disposed)
            return;

        if (setLanguage == null)
        {
            ReportChange("The game language setter is unavailable in this build.", isError: true);
            return;
        }

        var clientLanguage = (int)clientState.ClientLanguage;
        var target = requested ?? clientLanguage;
        var needsUpdate = clientState.IsLoggedIn || hasOverride;
        if (needsUpdate && !TrySetLanguage(target))
        {
            ReportChange("The game connection is unavailable. Try again once your character has loaded.", isError: true);
            return;
        }

        hasOverride = needsUpdate && target != clientLanguage;
        configuration.ReportedLanguage = requested;
        pluginInterface.SavePluginConfig(configuration);

        if (requested is null)
            ReportChange("Using the game client's language.");
        else if (needsUpdate)
            ReportChange($"Submitted {LanguageLetters[requested.Value]} as your reported language.");
        else
            ReportChange($"Saved {LanguageLetters[requested.Value]} for the next character login.");
    }

    private void ReportChange(string message, bool isError = false)
    {
        changeMessage = message;
        if (isError)
            chat.PrintError($"[XivLanguage] {message}");
        else
            chat.Print($"[XivLanguage] {message}");
    }

    private void ApplySavedPreference()
    {
        if (disposed || setLanguage == null || !clientState.IsLoggedIn || configuration.ReportedLanguage is not int language)
            return;

        if (TrySetLanguage(language))
            hasOverride = language != (int)clientState.ClientLanguage;
        else
            log.Warning("Could not submit the saved language preference.");
    }

    private bool TrySetLanguage(int language)
    {
        if (!framework.IsInFrameworkUpdateThread || setLanguage == null || language is < 0 or >= 4)
            return false;

        var game = GameFramework.Instance();
        if (game == null || !game->IsNetworkModuleInitialized)
            return false;

        var proxy = game->NetworkModuleProxy;
        if (proxy == null || proxy->NetworkModule == null)
            return false;

        return setLanguage(proxy, &language) != 0;
    }

    private sealed class LanguageWindow(Plugin plugin) : Window("XivLanguage", ImGuiWindowFlags.AlwaysAutoResize)
    {
        private static readonly string[] LanguageOptions = ["J — Japanese", "E — English", "D — German", "F — French"];

        public override void Draw()
        {
            var available = plugin.setLanguage != null;
            var saved = plugin.configuration.ReportedLanguage;

            ImGui.TextUnformatted("Reported language in Search Info");
            ImGui.BeginDisabled(!available);
            if (ImGui.RadioButton("Use the game client's language", saved is null))
                SelectLanguage(null);

            for (var index = 0; index < LanguageOptions.Length; index++)
            {
                if (ImGui.RadioButton(LanguageOptions[index], saved == index))
                    SelectLanguage(index);
            }

            ImGui.EndDisabled();

            var message = available ? plugin.changeMessage : "Language changes are unavailable in this game build.";
            if (message is not null)
                ImGui.TextWrapped(message);
        }

        private void SelectLanguage(int? language) =>
            _ = plugin.framework.RunOnFrameworkThread(() => plugin.ChangeLanguage(language));
    }
}
