"""Structural integration checks only; use AmbientWindowsRegression on Windows for clocks."""
from pathlib import Path
import re, struct
root=Path(__file__).resolve().parents[1]
src=root/'src'
def read(p): return (src/p).read_text()
passed=0
def check(name,condition):
 global passed
 assert condition,name
 passed+=1; print('PASS',name)
main=read('MainWindow.xaml.cs'); home=read('Views/HomeView.xaml.cs'); settings=read('Views/SettingsView.xaml.cs')
check('one shared wallpaper control in main and hero', 'controls:AnimatedWallpaper' in read('MainWindow.xaml') and 'controls:AnimatedWallpaper' in read('Views/HomeView.xaml'))
check('no duplicate hero field', 'views:HeroParticles' not in read('Views/HomeView.xaml'))
check('single foreground field, no duplicates behind content', 'AmbientPolicy.Resolve(' in main and 'ForegroundParticles.Mode = ambient.Particles;' in main and 'BackdropImage.ParticleMode = "none"' in main and 'HeroImage.ParticleMode = "none"' in home)
for name,control in [('AnimateWallpaper','ToggleWallpaperMotion'),('ThemeParticles','ToggleThemeParticles')]:
 check(name+' persisted and wired', f'public bool {name} {{ get; set; }} = true;' in read('Config.cs') and f'{control}.IsChecked = _cfg.{name};' in settings and f'_cfg.{name} = {control}.IsChecked == true;' in settings)
clock=read('Helpers/AmbientClock.cs')
check('system subscription removal', 'StaticPropertyChanged += SystemChanged' in clock and 'StaticPropertyChanged -= SystemChanged' in clock)
check('window subscription removal', all(f'_window.{e} -= WindowChanged;' in clock for e in ['Activated','Deactivated','StateChanged']))
check('monotonic bounded timing', 'Stopwatch.GetTimestamp()' in clock and 'AmbientPolicy.Delta(' in clock and 'FromMilliseconds(33)' in clock)
check('clock observes disabled and hidden controls', 'IsVisibleChanged +=' in clock and 'IsEnabledChanged +=' in clock)
check('seasonal overlay respects accessibility and activity', '!AmbientClock.MotionAllowed || !IsActive || WindowState == WindowState.Minimized' in main)
check('no decoding/network in animation ticks', all(x not in read('Controls/AnimatedWallpaper.cs')+read('Views/HeroParticles.xaml.cs') for x in ['HttpClient','File.Read','BitmapImage','BlurEffect','CompositionTarget.Rendering']))
check('render-only transforms and clipping', 'RenderTransform = transform' in read('Controls/AnimatedWallpaper.cs') and 'ClipToBounds = true' in read('Controls/AnimatedWallpaper.cs'))
check('petals have own geometry and tumbling', 'Data = Petal' in read('Views/HeroParticles.xaml.cs') and 'p.Scale.ScaleX =' in read('Views/HeroParticles.xaml.cs'))
check('theme mappings', all(pair in read('Services/ThemeCatalog.cs') for pair in ['"forest", "fireflies"','"hills", "leaves"','"sakura", "petals"','"ocean", "bubbles"','"lava", "embers"']))
# Parse JPEG dimensions using only the standard library, so CI does not need Pillow.
def jpeg_size(path):
 data=path.read_bytes(); assert data[:2]==b'\xff\xd8'; pos=2
 while pos<len(data):
  assert data[pos]==255; marker=data[pos+1]; length=int.from_bytes(data[pos+2:pos+4],'big')
  if marker in [0xc0,0xc1,0xc2]: return struct.unpack('>HH',data[pos+5:pos+9])[::-1]
  pos+=2+length
 raise AssertionError('missing SOF')
ids=re.findall(r'new\("([A-Za-z]+)",',read('Services/ThemeCatalog.cs'))
check('ten full HD local artworks',len(ids)==10 and all(jpeg_size(src/f'Assets/Backdrops/{i.lower()}.jpg')==(1920,1080) for i in ids))
check('art generator is included', (root/'tools/art/generate_backdrops.py').exists())
print(f'{passed}/{passed} ambient static checks passed; no WPF runtime executed.')
