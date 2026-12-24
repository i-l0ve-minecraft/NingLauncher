using NingLauncher;
using NingLauncher.Services;
Paths.AppDir=Path.Combine(Path.GetTempPath(),"ning-direct-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Paths.AppDir);
int count=0;
try
{
 await Check("missing profile fails before authentication",async()=>{ File.Delete(Paths.ConfigFile); await Reject(); Assert(Probe.Calls.Count==0); });
 await Check("missing stable instance ID",async()=>{ Config.Current.Instances.Clear(); await Reject(); Assert(!Probe.Calls.Contains("refresh")); });
 await Check("missing instance directory",async()=>{ Directory.Delete(Config.Current.Instances[0].Dir,true); await Reject(); });
 await Check("unfinished server pack cannot launch",async()=>{ Config.Current.Instances[0].ServerPackPending=true; await Reject(); Assert(!Probe.Calls.Contains("refresh")); });
 await Check("no account gives an actionable error",async()=>{ Config.Current.Accounts.Clear(); await Reject(); });
 await Check("expired login cannot bypass auth via debug environment",async()=>
 { Environment.SetEnvironmentVariable("NINGLAUNCHER_PLAY","test"); Probe.Refresh=false; try{await Reject(); Assert(Probe.Calls.Contains("reauth")&&!Probe.Calls.Contains("layout"));}finally{Environment.SetEnvironmentVariable("NINGLAUNCHER_PLAY",null);} });
 await Check("session without authenticated player rejected",async()=>{ Probe.Auth=false; await Reject(); });
 await Check("silent refresh succeeds before preparing game",async()=>{ Probe.Refresh=false; Probe.Reauth=true; await DirectInstanceLauncher.RunAsync("test"); Assert(Probe.Calls.IndexOf("reauth")<Probe.Calls.IndexOf("layout")); });
 await Check("Microsoft refresh is noninteractive and before downloads",async()=>
 { Config.Current.Accounts[0].Type="microsoft"; Probe.MicrosoftFails=true; await Reject(); Assert(Probe.Calls.Contains("microsoft:False")&&!Probe.Calls.Contains("runtime")); });
 await Check("active recovery trial blocks launch",async()=>{ Probe.Trial=true; await Reject(); Assert(Probe.Calls.Contains("restore")&&!Probe.Calls.Contains("layout")); });
 await Check("runtime precedes files, Java precedes short-lived grant",async()=>
 { await DirectInstanceLauncher.RunAsync("test"); var c=Probe.Calls; Assert(c.IndexOf("runtime")<c.IndexOf("install:fabric-exact")&&c.IndexOf("java")<c.IndexOf("grant")&&c.IndexOf("grant")<c.IndexOf("launch")); });
 await Check("required mods, server entry, backups, logs and exit cleanup retained",async()=>
 { Config.Current.BackupBeforeLaunch=Config.Current.BackupWorldsOnLaunch=true; await DirectInstanceLauncher.RunAsync("test"); Assert(new[]{"backup","mods","server","worlds","batch-end"}.All(Probe.Calls.Contains)&&Probe.Calls.Count(x=>x=="restore")==2&&Probe.Launched!.Value.Logs); });
 await Check("instance RAM, global JVM, chosen Java and console forwarded",async()=>
 { Config.Current.Instances[0].RamMbOverride=6144; Config.Current.ShowGameConsole=true; await DirectInstanceLauncher.RunAsync("test"); var p=Probe.Launched!.Value; Assert(p.Ram==6144&&p.Java=="selected-java"&&p.Jvm=="-Dtest=true"&&p.Console&&DownloadManager.Shared.BytesPerSecondLimit==102400); });
 await Check("catalog/optional world backup failure matches ordinary-play policy",async()=>
 { Probe.ModFails=Probe.WorldFails=true; Config.Current.BackupWorldsOnLaunch=true; await DirectInstanceLauncher.RunAsync("test"); Assert(Probe.Calls.Contains("launch")); });
 await Check("optional server auto-login grant is not required for offline world",async()=>
 { Probe.Grant=false; await DirectInstanceLauncher.RunAsync("test"); Assert(Probe.Calls.Contains("launch")); });
 await Check("expired session during preparation blocks game",async()=>
 { Probe.ExpireOnGrant=true; await Reject(); Assert(!Probe.Calls.Contains("launch")); });
 await Check("nonzero game exit yields actionable error after process exits",async()=>
 { Probe.ExitCode=7; await Reject(); Assert(Probe.Calls.Contains("launch")&&Probe.Calls.Contains("batch-end")); });
 Console.WriteLine($"{count}/{count} direct-launch orchestration tests passed with fakes. No real account, Java, Minecraft or WPF executed.");
}
finally{Directory.Delete(Paths.AppDir,true);}
async Task Check(string name,Func<Task> run)
{
 Probe.Reset(); Config.Current=new Config(); Config.Current.Accounts.Add(new Account()); var i=new Instance(); Config.Current.Instances.Add(i);
 File.WriteAllText(Paths.ConfigFile,"fixture"); Directory.CreateDirectory(i.SavesDir); await run(); count++; Console.WriteLine("PASS "+name);
}
void Assert(bool value){if(!value)throw new Exception("Assertion failed");}
async Task Reject(){try{await DirectInstanceLauncher.RunAsync("test");}catch(IOException ex){Assert(ex.Message.Length>10);return;}throw new Exception("Expected launch failure");}
