namespace TerminalLink;

internal static class ConnectorBuild {
#if TERMINALLINK_BETA
 internal const string Title="TerminalLink Beta",DataFolder="TerminalLinkBeta";
 internal const int DefaultPort=49444;
 internal static bool Production=>false;
#else
 internal const string Title="TerminalLink",DataFolder="TerminalLink";
 internal const int DefaultPort=49443;
 internal static bool Production=>true;
#endif
}

#if TERMINALLINK_BETA
// No production update commands, catalog, resume or health files in this build.
internal static class AutomaticUpdates {
 internal static bool Installed=>true;
 internal static bool Handle(string[] args)=>false;
 internal static Task Check(Func<bool> idle,Func<string> save,Action close,Action<string> notice)=>Task.CompletedTask;
 internal static string? Resume()=>null;
 internal static void Healthy(){}
}
#endif
