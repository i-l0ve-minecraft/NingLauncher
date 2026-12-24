using System.Text.Json;
using NingLauncher.Core.Notifications;
int count=0;
void Check(string name,bool value){if(!value)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
void Reject(string name,Action action){try{action();}catch(InvalidOperationException){Check(name,true);return;}throw new Exception(name);}
LauncherNotice Notice(string id,int order=0)=>new(){Id=id,Order=order,Pages=new(){new(){Text="Text"}}};
var q=new NoticeQueue();Check("empty queue",q.Current==null&&q.Count==0);q.Advance();
var late=Notice("late",50);var beta=Notice("beta");var alpha=Notice("alpha");
q.Replace(new[]{late,beta,alpha});Check("priority and stable tie order",q.Current==alpha&&q.Count==3);
q.Advance();Check("next is sequential",q.Current==beta&&q.Count==2);q.Advance();Check("last notice",q.Current==late);q.Advance();Check("queue finishes",q.Current==null&&q.Count==0);
q.Replace(new[]{alpha,alpha,beta});Check("duplicate IDs filtered",q.Count==2);
q.Clear();Check("logout clears queue",q.Count==0&&q.Current==null);
var disabled=Notice("disabled");disabled.Enabled=false;var empty=new LauncherNotice{Id="empty"};
q.Replace(new[]{disabled,empty,alpha});Check("disabled and empty ignored",q.Count==1&&q.Current==alpha);
q.Replace(new[]{late});Check("new login snapshot replaces previous account",q.Count==1&&q.Current==late);
q.Advance();q.Replace(new[]{alpha});Check("new announcement independent of first-run state",q.Current==alpha);
var opts=new JsonSerializerOptions{PropertyNameCaseInsensitive=true};
var feed=JsonSerializer.Deserialize<NoticeFeed>("""{"pack":{"name":"NingMine 6","mcVersion":"1.21.1","loader":"neoforge"},"notices":[{"id":"welcome","revision":7,"allowDismiss":true,"pages":[{"text":"One","actions":[{"type":"create_pack","label":"Создать"}]},{"text":"Two"}]}]}""",opts)!;
Check("server camelCase feed",feed.Notices[0].Revision==7&&feed.Notices[0].AllowDismiss);
Check("multipage action payload",feed.Notices[0].Pages.Count==2&&feed.Notices[0].Pages[0].Actions[0].Type=="create_pack");
var pack=new ServerPack();pack.Validate();Check("official default",pack.Name=="NingMine 6"&&pack.McVersion=="1.21.1"&&pack.Loader=="neoforge");
var key=pack.InstallationKey();pack.Name="Renamed";Check("rename resumes same owned instance",pack.InstallationKey()==key);
pack.McVersion="1.21.4";Check("Minecraft change creates separate instance key",pack.InstallationKey()!=key);pack.McVersion="1.21.1";
pack.Loader="fabric";Check("loader change creates separate key",pack.InstallationKey()!=key);pack.Loader="neoforge";
pack.LoaderVersion="21.1.1";Check("pinned loader version changes key",pack.InstallationKey()!=key);pack.LoaderVersion="";
pack.Id="next-season";Check("pack id isolates installations",pack.InstallationKey()!=key);
pack.Enabled=false;Reject("disabled pack cannot create",pack.Validate);pack.Enabled=true;
pack.Loader="unknown";Reject("unknown loader rejected",pack.Validate);pack.Loader="vanilla";pack.Validate();Check("vanilla supported",true);
pack.McVersion="";Reject("empty version rejected",pack.Validate);
foreach(var value in new[]{"javascript:alert(1)","http://example.invalid","file:///test","https://user:pass@example.invalid","not a URL"})
 Check("unsafe link rejected: "+value,new NoticeAction{Type="link",Value=value}.IsSafeLink()==false);
Check("HTTPS accepted",new NoticeAction{Type="link",Value="https://example.invalid/help"}.IsSafeLink());
Check("link value cannot change action type",!new NoticeAction{Type="rules",Value="https://example.invalid"}.IsSafeLink());
foreach (var valid in new[] { "[]", "{\"mods\":[]}", "{\"mods\":[{\"id\":\"a\",\"required\":true}],\"required\":[\"a\"]}" })
{
    RequiredCatalog.Validate(valid); Check("valid strict catalog " + valid, true);
}
foreach (var bad in new[] { "{}", "null", "{\"mods\":{}}", "[null]", "[{}]", "[{\"id\":\"a\"},{\"id\":\"A\"}]", "{\"mods\":[],\"required\":[\"missing\"]}", "[{\"id\":\"a\",\"required\":\"yes\"}]", "{\"mods\":[],\"required\":false}" })
{
    bool rejected = false; try { RequiredCatalog.Validate(bad); } catch { rejected = true; }
    Check("malformed strict catalog rejected " + bad, rejected);
}
Console.WriteLine($"{count}/{count} notification core checks passed.");
