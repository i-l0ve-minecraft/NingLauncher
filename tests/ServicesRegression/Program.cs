using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NingLauncher;
using NingLauncher.Services;

string root = Path.Combine(Path.GetTempPath(), "ning-services-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root); Paths.AppDir = root;
int passed = 0;
try
{
 await Test("download completes and verifies hash", async () =>
 {
  var data = Encoding.UTF8.GetBytes("verified payload"); var manager = Manager(data);
  string path = P("file.bin"); await manager.DownloadAsync("https://test/data", path, "test", hash: Hash(data));
  Equal(File.ReadAllBytes(path), data); Assert(manager.Snapshot()[0].State == DownloadState.Completed);
 });
 await Test("hash mismatch preserves destination", async () =>
 {
  string path = P("hash.bin"); File.WriteAllText(path, "original"); var manager = Manager(new byte[8]);
  await Throws<IOException>(() => manager.DownloadAsync("https://test/data", path, "test", hash: new string('0',64)));
  Assert(File.ReadAllText(path) == "original"); Assert(!Directory.GetFiles(root,"*.part").Any());
 });
 await Test("declared size limit rejects download", async () => await Throws<IOException>(() => Manager(new byte[32]).DownloadAsync("https://test/data", P("large.bin"), "test", maxBytes: 16)));
 await Test("unknown-length response enforces actual size", async () =>
 {
  var manager = new DownloadManager(new HttpClient(new FakeHandler(() => new SlowContent(new byte[64], 1))));
  await Throws<IOException>(() => manager.DownloadAsync("https://test/data", P("chunk.bin"), "test", maxBytes: 20));
 });
 await Test("queue serializes concurrent requests", async () =>
 {
  var handler = new FakeHandler(() => new SlowContent(new byte[4096], 15)); var manager = new DownloadManager(new HttpClient(handler));
  await Task.WhenAll(Enumerable.Range(0,4).Select(n => manager.DownloadAsync("https://test/"+n, P("queue"+n), "test")));
  Assert(handler.Requests == 4); Assert(handler.MaxActive == 1); Assert(manager.Snapshot().All(j => j.State == DownloadState.Completed));
 });
 await Test("pause freezes transfer and resume completes", async () =>
 {
  var manager = new DownloadManager(new HttpClient(new FakeHandler(() => new SlowContent(new byte[8192], 12))));
  var work = manager.DownloadAsync("https://test/data", P("pause.bin"), "test"); var job = manager.Snapshot().Single();
  await Until(() => job.Received > 0); job.Pause(); await Task.Delay(80); long received = job.Received; await Task.Delay(150);
  Assert(job.Received == received && job.State == DownloadState.Paused); job.Resume(); await work;
 });
 await Test("cancel paused download removes temporary file", async () =>
 {
  var manager = new DownloadManager(new HttpClient(new FakeHandler(() => new SlowContent(new byte[8192], 20))));
  var work = manager.DownloadAsync("https://test/data", P("cancel.bin"), "test"); var job = manager.Snapshot().Single();
  job.Pause(); job.Cancel(); await Throws<OperationCanceledException>(() => work); Assert(job.State == DownloadState.Cancelled); Assert(!File.Exists(P("cancel.bin")));
 });
 await Test("cancel queued job does not block next job", async () =>
 {
  var manager = new DownloadManager(new HttpClient(new FakeHandler(() => new SlowContent(new byte[512],20))));
  var first = manager.DownloadAsync("https://test/1", P("c1"), "test"); manager.Snapshot()[0].Pause();
  var second = manager.DownloadAsync("https://test/2", P("c2"), "test"); manager.Snapshot()[1].Cancel();
  await Throws<OperationCanceledException>(() => second); manager.Snapshot()[0].Resume(); await first;
  await manager.DownloadAsync("https://test/3", P("c3"), "test");
 });
 await Test("bandwidth limit delays transfer", async () =>
 {
  var manager = Manager(new byte[8192]); manager.BytesPerSecondLimit = 8192; var watch = Stopwatch.StartNew();
  await manager.DownloadAsync("https://test/slow", P("limit.bin"), "test"); Assert(watch.ElapsedMilliseconds >= 850);
 });
 await Test("HTTP failure leaves existing target intact", async () =>
 {
  var manager = new DownloadManager(new HttpClient(new FakeHandler(() => new ByteArrayContent(new byte[8]), HttpStatusCode.NotFound)));
  File.WriteAllText(P("404"), "ok"); await Throws<HttpRequestException>(() => manager.DownloadAsync("https://test/404", P("404"), "test")); Assert(File.ReadAllText(P("404")) == "ok");
 });
 await Test("invalid URL scheme rejected", async () => await Throws<ArgumentException>(() => Manager(new byte[0]).DownloadAsync("file:///tmp/x", P("bad"), "test")));
 await Test("path traversal and absolute paths rejected", async () =>
 {
  foreach (var path in new[]{"../escape", "..\\escape", "/etc/passwd", "C:\\escape", "foo:bar"}) await Throws<IOException>(() => Task.Run(() => SafeFiles.Under(root,path)));
 });
 await Test("symlink traversal rejected", async () =>
 {
  string outside = P("outside"); Directory.CreateDirectory(outside); string link = P("link"); Directory.CreateSymbolicLink(link, outside);
  await Throws<IOException>(() => Task.Run(() => SafeFiles.Files(link).ToArray())); Directory.Delete(link);
 });
 await Test("zip traversal rejected", async () =>
 {
  string zip = Zip("traversal.zip", ("../escape.txt","bad")); await Throws<IOException>(() => Task.Run(() => SafeFiles.ExtractZip(zip, P("extracted")))); Assert(!File.Exists(P("escape.txt")));
 });
 await Test("zip expansion bound enforced", async () =>
 {
  string zip = Zip("large.zip", ("file", new string('x',100))); await Throws<IOException>(() => Task.Run(() => SafeFiles.ExtractZip(zip,P("expand"),20)));
 });
 await Test("snapshot only includes saves and config", async () =>
 {
  string source = P("snap-source"); Write(source,"saves/world/level.dat","one"); Write(source,"config/a","config"); Write(source,"mods/no.jar","exclude");
  string zip = await SnapshotStore.CreateAsync(source,P("snapshots"),2); using var archive = ZipFile.OpenRead(zip);
  Assert(archive.Entries.All(e => e.FullName.StartsWith("saves/") || e.FullName.StartsWith("config/")));
 });
 await Test("snapshot retention keeps last N", async () =>
 {
  string source = P("snap-source"), backups = P("retention"); for (int i=0;i<4;i++) await SnapshotStore.CreateAsync(source,backups,2); Assert(SnapshotStore.List(backups).Length == 2);
 });
 await Test("restore oldest snapshot stages before rotation", async () =>
 {
  string source = P("restore-source"), backups = P("restore-backups"); Write(source,"saves/w/level.dat","old"); Write(source,"config/a","old-config");
  string oldest = await SnapshotStore.CreateAsync(source,backups,2); Write(source,"saves/w/level.dat","new"); await SnapshotStore.CreateAsync(source,backups,2);
  Write(source,"saves/w/level.dat","latest"); await SnapshotStore.RestoreAsync(source,backups,oldest,2);
  Assert(File.ReadAllText(Path.Combine(source,"saves/w/level.dat")) == "old"); Assert(SnapshotStore.List(backups).Length == 2);
 });
 await Test("malformed snapshot cannot erase user folders", async () =>
 {
  string source = P("safe-restore"), backups = P("invalid-backups"); Write(source,"saves/world/file","keep"); Directory.CreateDirectory(backups);
  string bad = Zip("invalid-backups/bad.zip", ("config/a","x")); await Throws<IOException>(() => SnapshotStore.RestoreAsync(source,backups,bad,2));
  Assert(File.ReadAllText(Path.Combine(source,"saves/world/file")) == "keep");
 });
 await Test("cancelled backup leaves no partial archive", async () =>
 {
  using var cts = new CancellationTokenSource(); cts.Cancel(); await Throws<OperationCanceledException>(() => SnapshotStore.CreateAsync(P("snap-source"),P("cancel-backups"),2,cts.Token)); Assert(SnapshotStore.List(P("cancel-backups")).Length == 0);
 });
 await Test("health distinguishes changed saves from managed mods", async () =>
 {
  var i = NewInstance(); Write(i.Dir,"saves/world/data","edited"); Write(i.Dir,"mods/demo.jar","changed");
  i.ManagedFiles.Add(new(){Path="saves/world/data",Hash=Hash(Encoding.UTF8.GetBytes("original")),Url="https://test/world"});
  i.ManagedFiles.Add(new(){Path="mods/demo.jar",Hash=Hash(new byte[1]),Url="https://test/mod"});
  var report = await InstanceHealthService.CheckAsync(i); Assert(report.Single(r=>r.Path=="saves/world/data").Repairable == false); Assert(report.Single(r=>r.Path=="mods/demo.jar").Repairable);
 });
 await Test("health respects disabled mod and missing untracked folders", async () =>
 {
  var i=NewInstance(); byte[] data=Encoding.UTF8.GetBytes("ok"); Write(i.Dir,"mods/demo.jar.disabled","ok"); i.ManagedFiles.Add(new(){Path="mods/demo.jar",Hash=Hash(data)});
  var report=await InstanceHealthService.CheckAsync(i); Assert(report.Single(r=>r.Path=="mods/demo.jar").Status=="OK"); Assert(!report.Any(r=>r.Repairable));
 });
 await Test("health checks shared library hashes from version manifest", async () =>
 {
  var i=NewInstance(); Write(Paths.SharedVersions,"test/test.json","""{"libraries":[{"downloads":{"artifact":{"path":"a/b.jar","sha1":"0000000000000000000000000000000000000000","url":"https://test/lib"}}}]}""");
  var report=await InstanceHealthService.CheckAsync(i); Assert(report.Any(r=>r.Library && r.Repairable));
 });
 await Test("OOM diagnosis does not invent suspect mods", () =>
 {
  var result=CrashAnalyzer.Analyze("java.lang.OutOfMemoryError: Java heap space",new[]{"good.jar"}); Assert(result.Message.Contains("памяти") && result.Suspects.Length==0); return Task.CompletedTask;
 });
 await Test("suspect only comes from actual jar in error lines", () =>
 {
  var result=CrashAnalyzer.Analyze("INFO loaded good.jar\nERROR mixin conflict bad.jar\nERROR ghost.jar",new[]{"good.jar","bad.jar"}); Assert(result.Suspects.SequenceEqual(new[]{"bad.jar"})); return Task.CompletedTask;
 });
 await Test("trial launch restores exact disabled jars", () =>
 {
  var i=NewInstance(); Write(i.Dir,"mods/bad.jar","mod"); Write(i.Dir,"mods/old.jar.disabled","off"); CrashRecoveryService.Begin(i,new[]{"bad.jar"}); Assert(!File.Exists(Path.Combine(i.ModsDir,"bad.jar")));
  CrashRecoveryService.Restore(i); Assert(File.ReadAllText(Path.Combine(i.ModsDir,"bad.jar"))=="mod"); Assert(File.Exists(Path.Combine(i.ModsDir,"old.jar.disabled"))); Assert(!CrashRecoveryService.HasTrial(i)); return Task.CompletedTask;
 });
 await Test("trial recovery preserves both files on conflict", async () =>
 {
  var i=NewInstance(); Write(i.Dir,"mods/bad.jar","old"); CrashRecoveryService.Begin(i,new[]{"bad.jar"}); Write(i.Dir,"mods/bad.jar","new");
  await Throws<IOException>(()=>Task.Run(()=>CrashRecoveryService.Restore(i))); Assert(File.Exists(Path.Combine(i.ModsDir,"bad.jar.disabled")) && CrashRecoveryService.HasTrial(i));
 });
 await Test("storage excludes external and shared caches", () =>
 {
  var i=NewInstance(); Write(i.Dir,"mods/a.jar","123"); Write(i.Dir,"saves/data","12345"); string external=P("external"); Write(external,"mods/foreign.jar","external");
  var cfg=new Config{Instances=new(){i,new(){RootDir=external}}}; var rows=StorageService.Scan(cfg); Assert(rows.Any(r=>r.Category=="Моды" && r.Bytes==3)); Assert(rows.All(r=>!r.Path.StartsWith(external) && !r.Path.Contains("shared"))); return Task.CompletedTask;
 });
 await Test("cleanup rejects arbitrary paths", async () =>
 {
  string foreign=P("foreign"); Write(foreign,"data","keep"); await Throws<IOException>(()=>Task.Run(()=>StorageService.Clean(new(),new[]{new StorageItem{Path=foreign}}))); Assert(File.Exists(Path.Combine(foreign,"data")));
 });
 await Test("config copies rotate and restore without rolling back session", async () =>
 {
  for(int n=0;n<4;n++) ConfigBackupService.Queue(JsonSerializer.Serialize(new Config{RamMb=1024+n,Accounts="old-account",Session="old-session"}),2);
  var target=new Config(); // Await the background chain via RestoreAsync after queue drain.
  await Until(()=>ConfigBackupService.List().Length==2 && File.ReadAllText(ConfigBackupService.List()[0]).Contains("1027"));
  string selected=ConfigBackupService.List()[0]; await ConfigBackupService.RestoreAsync(selected,target);
  Assert(target.RamMb==1027 && target.Accounts=="live-account" && target.Session=="live-session"); Assert(ConfigBackupService.List().Length==2);
 });
 await Test("normalized manifest path cannot repair saves", async () =>
 {
  var i=NewInstance(); Write(i.Dir,"saves/world/data","keep");
  i.ManagedFiles.Add(new(){Path="mods/../saves/world/data",Hash=Hash(new byte[1]),Url="https://test/world"});
  var report=await InstanceHealthService.CheckAsync(i); Assert(!report.Single(r=>r.Path=="mods/../saves/world/data").Repairable);
  await Throws<IOException>(()=>InstanceHealthService.RepairAsync(i,new[]{new HealthItem("fake","fake",true,i.ManagedFiles[0])}));
 });
 await Test("backup batches create one pre-change snapshot", async () =>
 {
  var i=NewInstance(); Write(i.Dir,"saves/world/data","keep");
  using(BackupService.BeginBatch()) { await BackupService.BeforeModChangeAsync(i,default); using(BackupService.BeginBatch()) await BackupService.BeforeModChangeAsync(i,default); }
  Assert(SnapshotStore.List(BackupService.Root(i)).Length==1);
  using(BackupService.BeginBatch()) await BackupService.BeforeModChangeAsync(i,default);
  Assert(SnapshotStore.List(BackupService.Root(i)).Length==2);
 });
 Console.WriteLine($"PASS {passed} service regression tests");
}
finally { Directory.Delete(root,true); }

async Task Test(string name, Func<Task> test) { await test(); Console.WriteLine("PASS " + name); passed++; }
string P(string path) => Path.Combine(root,path);
Instance NewInstance() { var i=new Instance(); Directory.CreateDirectory(i.Dir); return i; }
static DownloadManager Manager(byte[] data)=>new(new HttpClient(new FakeHandler(()=>new ByteArrayContent(data))));
static string Hash(byte[] data)=>Convert.ToHexString(SHA256.HashData(data));
static void Assert(bool check) { if(!check) throw new Exception("Assertion failed"); }
static void Equal(byte[] a,byte[] b)=>Assert(a.SequenceEqual(b));
static async Task Throws<T>(Func<Task> action) where T:Exception { try{await action();}catch(T){return;} throw new Exception("Expected "+typeof(T).Name); }
static async Task Until(Func<bool> check) { for(int n=0;n<200;n++) { if(check()) return; await Task.Delay(25); } throw new TimeoutException(); }
static void Write(string root,string relative,string text) { string p=Path.Combine(root,relative); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p,text); }
string Zip(string name,params (string Name,string Text)[] entries) { string path=P(name); Directory.CreateDirectory(Path.GetDirectoryName(path)!); using var zip=ZipFile.Open(path,ZipArchiveMode.Create); foreach(var e in entries){using var writer=new StreamWriter(zip.CreateEntry(e.Name).Open());writer.Write(e.Text);} return path; }
sealed class FakeHandler(Func<HttpContent> content,HttpStatusCode status=HttpStatusCode.OK):HttpMessageHandler
{
 public int Requests,Active,MaxActive;
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
 {
  Requests++; int active=Interlocked.Increment(ref Active); MaxActive=Math.Max(MaxActive,active);
  var c=content(); if(c is SlowContent slow) slow.Done=()=>Interlocked.Decrement(ref Active); else Interlocked.Decrement(ref Active);
  return Task.FromResult(new HttpResponseMessage(status){Content=c});
 }
}
sealed class SlowContent(byte[] data,int delay):HttpContent
{
 public Action? Done;
 protected override Task<Stream> CreateContentReadStreamAsync()=>Task.FromResult<Stream>(new SlowStream(data,delay));
 protected override Task SerializeToStreamAsync(Stream stream,TransportContext? context)=>stream.WriteAsync(data).AsTask();
 protected override bool TryComputeLength(out long length){length=0;return false;}
 protected override void Dispose(bool disposing){if(disposing)Done?.Invoke();base.Dispose(disposing);}
}
sealed class SlowStream(byte[] data,int delay):MemoryStream(data)
{
 public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default){await Task.Delay(delay,ct);return await base.ReadAsync(buffer[..Math.Min(buffer.Length,256)],ct);}
}
