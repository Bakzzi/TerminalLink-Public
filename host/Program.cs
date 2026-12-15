namespace TerminalLink;
internal static class Program {
 [STAThread] static void Main(string[] args) {
#if TERMINALLINK_BETA
  if(args.Length>0&&args[0] is BetaFirewall.Command or BetaFirewall.RevokeCommand){Environment.ExitCode=BetaFirewall.Serve(args);return;}
#endif
  if(AutomaticUpdates.Handle(args))return;
  if(args.Length==1&&args[0]=="--register-ssh-read"){try{RemoteCodexFeed.Register();}catch{Console.Error.WriteLine("SSH registration failed.");Environment.ExitCode=1;}return;}
  if(args.Length==3&&args[0]=="--publish-files"){SharedFiles.PublishCommand(args[1],args[2]);return;}
  if(args.Length==5&&args[0]=="--new-tab"){NewTerminal.Agent(int.Parse(args[1]),long.Parse(args[2]),long.Parse(args[3]),int.Parse(args[4]));return;}
  if(args.Length==5&&args[0]=="--close-tab"){CloseTerminal.Agent(int.Parse(args[1]),long.Parse(args[2]),long.Parse(args[3]),int.Parse(args[4]));return;}
  if(args.Length==1&&args[0]=="--console-titles"){ConsoleNative.TitleAgent();return;}
  if(args.Length==1&&args[0]=="--console-sampler"){ConsoleSampler.Agent();return;}
  if(args.Length is 3 or 4&&args[0]=="--console-agent"){
   var capture=args.Length==4?Enum.Parse<ConsoleCapture>(args[3]):ConsoleCapture.Full;
   ConsoleNative.Agent(int.Parse(args[1]),long.Parse(args[2]),capture);return;
  }

#if TESTING
  if(args.Length==4&&args[0]=="--message-receipt-fixture"){Environment.ExitCode=RecoveryChecks.Probe(args[1],args[2],args[3]);return;}
  if(args.Length==4&&args[0]=="--upload-receipt-fixture"){Environment.ExitCode=SharedUploadChecks.Probe(args[1],args[2],args[3]);return;}
  if(args.Length==3&&args[0]=="--attachment-read-probe"){ReadOnlyProbe.Attachment(args[1],args[2]);return;}
  if(args.Length==2&&args[0]=="--delivery-read-probe"){ReadOnlyProbe.Delivery(args[1]).GetAwaiter().GetResult();return;}
  if(args.Length==2&&args[0]=="--hub-read-probe"){ReadOnlyProbe.Hub(args[1]);return;}
  if(args.Length==3&&args[0]=="--read-only-probe"){ReadOnlyProbe.Run(args[1],int.Parse(args[2]));return;}
  if(args.Length==1&&args[0]=="--public-checks"){try{PublicChecks.Run();}catch(Exception e){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"public-checks.txt"),e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==1&&args[0]=="--self-test"){SelfTest.Run().GetAwaiter().GetResult();return;}
#endif
  ApplicationConfiguration.Initialize();
  if(args.Length==2&&args[0]=="--theme-preview"){
   try{ConnectorThemePreview.Run(args[1]);}catch(Exception e){Directory.CreateDirectory(args[1]);File.WriteAllText(Path.Combine(args[1],"connector-ui-error.txt"),e.ToString());Environment.ExitCode=1;}return;
  }

  // The login shortcut and Desktop may start the same installed connector together.
  bool first=true;
  using var user=AutomaticUpdates.Installed?System.Security.Principal.WindowsIdentity.GetCurrent():null;
  using var instance=user==null?null:new Mutex(true,@"Local\"+ConnectorBuild.DataFolder+".PC."+user.User!.Value,out first);
  if(!first)return;
  try{Application.Run(new MainForm(args));}
  finally{instance?.ReleaseMutex();}
 }
}
