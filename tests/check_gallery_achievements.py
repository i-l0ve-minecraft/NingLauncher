"""Static source contracts; not Windows UI execution or an in-game event test."""
from pathlib import Path
import xml.etree.ElementTree as ET
p = Path(__file__).resolve().parents[1]
v = p / 'src/Views'
checks = 0
def check(name, ok):
    global checks
    assert ok, name
    checks += 1
    print('PASS', name)
s = (v / 'ScreenshotsView.xaml.cs').read_text()
x = (v / 'ScreenshotsView.xaml').read_text()
a = (v / 'AchievementsView.xaml.cs').read_text()
check('dedicated screenshot navigation exists', 'NavScreenshots' in (p/'src/MainWindow.xaml').read_text())
check('All and instance names in folder selector', 'new FolderOption(null, "Все")' in s and 'f.Name' in s)
check('favorite control and file reveal', 'Favorite_Click' in x and 'Reveal_Click' in x)
check('expanded viewer supports keyboard and stale-response guard', 'Key.Escape' in s and 'Key.Right' in s and 'generation != _generation' in s)
check('preview releases original image handles', 'BitmapCacheOption.OnLoad' in s and 'using var stream' in s)
check('bounded image decode and paging', 'PageSize = 48' in s and 'DecodeGate.WaitAsync(ct)' in s and '128_000_000' in s)
check('gallery unload cancels work and polling', '_timer.Stop(); _scan?.Cancel(); _images?.Cancel();' in s)
check('favorite scan race is rebased', '_library.WithCurrentFavorites(result.Items)' in s)
check('achievement fetch uses existing auth', '_auth.IsAuthenticated' in a and '_api.GetAsync<AchievementPage>' in a)
check('account changes and unload clear private history', '_auth.PlayerChanged += AccountChanged' in a and 'Unloaded +=' in a and 'History.ItemsSource = null' in a)
check('stale account responses discarded', 'token != _auth.Token' in a and 'generation != _generation' in a)
check('stable snapshot pagination forwarded', '&snapshotAt=' in a and '&snapshotRevision=' in a)
check('expiry, no-link, no-api and archive-error are distinct', all(t in a for t in ['StatusCode: 401','identity_unlinked','StatusCode: 404 or 405','StatusCode: 503']))
check('partial history is explicit', 'История частичная' in a and 'дата получения может быть неизвестна' in a)
for file in ['ScreenshotsView.xaml', 'AchievementsView.xaml']:
    ET.parse(v / file)
    check(file + ' parses', True)
print(f'{checks}/{checks} static feature contracts passed; no UI runtime exercised.')
