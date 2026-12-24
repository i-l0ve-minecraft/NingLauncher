using NingLauncher.Core.Gallery;
using NingLauncher.Core.Achievements;
using System.Text.Json;

string root = Path.Combine(Path.GetTempPath(), "ning-gallery-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
int count = 0;
try
{
 var alpha = Path.Combine(root, "alpha", "screenshots"); var beta = Path.Combine(root, "beta", "screenshots");
 Directory.CreateDirectory(alpha); Directory.CreateDirectory(beta);
 File.WriteAllText(Path.Combine(alpha, "same.png"), "not decoded by index");
 File.WriteAllText(Path.Combine(beta, "same.png"), "another image");
 File.WriteAllText(Path.Combine(alpha, "notes.txt"), "not a screenshot");
 File.WriteAllText(Path.Combine(alpha, "upper.JPG"), "photo");
 Directory.CreateDirectory(Path.Combine(alpha, "nested")); File.WriteAllText(Path.Combine(alpha, "nested", "hidden.png"), "no recursion");
 File.SetLastWriteTimeUtc(Path.Combine(alpha, "same.png"), DateTime.UtcNow.AddDays(-2));
 var folders = new[] { new ScreenshotFolder("a", "Alpha", alpha), new ScreenshotFolder("b", "Beta", beta), new ScreenshotFolder("empty", "Empty", Path.Combine(root, "empty")) };
 var favorites = Path.Combine(root, "favorites.json"); var library = new ScreenshotLibrary(favorites);
 var all = library.Scan(folders).Items;
 Check("All includes both instances and uppercase extension, ignores other files and nested folders", all.Count == 3);
 Check("same filename retains instance ownership", all.Count(x => x.FileName == "same.png") == 2 && all.Select(x => x.Key).Distinct().Count() == 3);
 Check("newest first by default", all.Last().Key == "a/same.png");
 library.SetFavorite("a/same.png", true);
 Check("older favorite moves ahead of newest", library.Scan(folders).Items[0].Key == "a/same.png");
 library = new ScreenshotLibrary(favorites);
 Check("favorite survives reload", library.Scan(folders).Items[0].IsFavorite);
 var renamed = new[] { folders[0] with { Name = "Renamed" } };
 Check("favorite survives instance rename", library.Scan(renamed).Items[0] is { IsFavorite: true, InstanceName: "Renamed" });
 library.SetFavorite("a/same.png", false);
 Check("unfavorite persists", !new ScreenshotLibrary(favorites).Scan(folders).Items.Any(x => x.IsFavorite));
 var staleScan = library.Scan(folders).Items; library.SetFavorite("a/same.png", true);
 Check("in-flight scan cannot revert a new favorite", library.WithCurrentFavorites(staleScan)[0].IsFavorite);
 library.SetFavorite("a/same.png", false);
 Check("original image is untouched", File.ReadAllText(Path.Combine(alpha, "same.png")) == "not decoded by index");
 Check("empty/missing folder is not an error", library.Scan(new[] { folders[2] }).Items.Count == 0);
 using (var cts = new CancellationTokenSource()) { cts.Cancel(); Throws<OperationCanceledException>("scan cancellation", () => library.Scan(folders, cts.Token)); }
 File.Delete(Path.Combine(beta, "same.png"));
 Check("deleted image disappears on refresh", library.Scan(folders).Items.Count == 2);
 File.WriteAllText(Path.Combine(beta, "new.png"), "new");
 Check("new image appears on refresh", library.Scan(folders).Items.Any(x => x.Key == "b/new.png"));
 File.WriteAllText(favorites, "{broken"); library = new ScreenshotLibrary(favorites);
 Check("corrupt favorites reports warning", library.Warning != null && library.Scan(folders).Warnings.Count == 1);
 Throws<IOException>("corrupt favorites cannot be overwritten", () => library.SetFavorite("x", true));
 Check("corrupt original is preserved", File.ReadAllText(favorites) == "{broken");
 Check("no temporary files remain", Directory.GetFiles(root, "*.tmp").Length == 0);

 var uuid = Guid.NewGuid().ToString(); long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
 AchievementPage Page() => new() { SchemaVersion = 1, PlayerUuid = uuid, TrackingSince = now - 100, SnapshotAt = now, SnapshotRevision = 2, HistoryPartial = true, Total = 1,
   Entries = new() { new() { Id = "minecraft:story/mine_stone", Title = "Stone", Description = "Server award", Frame = "TASK", ObservedAt = now - 1, CompletedAt = null, Origin = "current_world" } } };
 var page = Page(); page.Validate(uuid.Replace("-", "")); Check("server page accepts normalized UUID", true);
 Check("imported timestamp is not presented as completion", page.Entries[0].DateLabel.Contains("неизвестна"));
 Throws<InvalidDataException>("wrong owner rejected", () => page.Validate(Guid.NewGuid().ToString()));
 page = Page(); page.SchemaVersion = 2; Throws<InvalidDataException>("unknown schema rejected", () => page.Validate(uuid));
 page = Page(); page.Entries[0].CompletedAt = now + 1; Throws<InvalidDataException>("impossible completion date rejected", () => page.Validate(uuid));
 page = Page(); page.Entries.Add(page.Entries[0]); page.Total = 2; Throws<InvalidDataException>("duplicate awards rejected", () => page.Validate(uuid));
 page = Page(); page.NextCursor = "bad"; Throws<InvalidDataException>("unrelated pagination cursor rejected", () => page.Validate(uuid));
 var previous = Page(); previous.NextCursor = "minecraft:story/iron"; previous.Total = 2;
 page = Page(); page.Total = 2; page.Validate(uuid, previous); Check("stable next page accepted", true);
 page.SnapshotAt--; Throws<InvalidDataException>("snapshot drift rejected", () => page.Validate(uuid, previous));
 page = Page(); page.Total = 2; previous.NextCursor = page.Entries[0].Id; Throws<InvalidDataException>("repeated page rejected", () => page.Validate(uuid, previous));
 page = Page(); page.Entries.Clear(); page.Total = 0; page.Validate(uuid); Check("confirmed empty page accepted", true);
 var roundtrip = JsonSerializer.Deserialize<AchievementPage>(JsonSerializer.Serialize(Page()))!; roundtrip.Validate(uuid);
 Check("wire-model roundtrip preserves unknown date", roundtrip.Entries[0].CompletedAt == null);
 Console.WriteLine($"{count}/{count} checks passed. No WPF runtime or game server executed.");
}
finally { Directory.Delete(root, true); }
void Check(string name, bool ok) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); count++; }
void Throws<T>(string name, Action action) where T : Exception { try { action(); } catch (T) { Check(name, true); return; } throw new Exception("Expected " + typeof(T).Name + ": " + name); }
