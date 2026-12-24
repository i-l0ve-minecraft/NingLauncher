"""Static regressions only; not a replacement for a Windows UI test."""
from pathlib import Path
import re
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1] / 'src'
ns = {'w': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'}
key = '{http://schemas.microsoft.com/winfx/2006/xaml}Key'
name = '{http://schemas.microsoft.com/winfx/2006/xaml}Name'
count = 0
for file in root.rglob('*.xaml'):
    if 'obj' in file.parts or 'bin' in file.parts:
        continue
    ET.parse(file)
    count += 1
print(f'PASS {count} XAML files parse')

def luminance(color):
    channels = [int(color[i:i+2], 16)/255 for i in (1, 3, 5)]
    linear = [c/12.92 if c <= .04045 else ((c+.055)/1.055)**2.4 for c in channels]
    return sum(c*w for c, w in zip(linear, (.2126, .7152, .0722)))

for theme in ('Dark', 'Light'):
    tree = ET.parse(root / 'Themes' / f'{theme}.xaml')
    colors = {el.get(key): el.get('Color') for el in tree.findall('w:SolidColorBrush', ns)}
    for fg, bg in [('Text', 'Bg'), ('Muted', 'Bg'), ('Text', 'Card'), ('Muted', 'Card'),
                   ('Muted', 'Card2'), ('OnAccent', 'Accent'), ('OnAccent', 'AccentHover'), ('Accent', 'AccentDim')]:
        light, dark = sorted((luminance(colors[fg]), luminance(colors[bg])), reverse=True)
        ratio = (light+.05)/(dark+.05)
        assert ratio >= 4.5, (theme, fg, bg, ratio)
        print(f'PASS {theme} {fg}/{bg}: {ratio:.2f}:1')

app = ET.parse(root / 'App.xaml')
combo = app.find('.//w:Style[@x:Key="NingCombo"]', {**ns, 'x': 'http://schemas.microsoft.com/winfx/2006/xaml'})
assert any(el.get(name) == 'PART_Popup' for el in combo.iter()), 'ComboBox popup contract'
assert 'Value="Horizontal"' in (root / 'App.xaml').read_text(), 'Horizontal scrollbar trigger'
assert 'ScrollBar.PageRightCommand' in (root / 'App.xaml').read_text(), 'Horizontal paging'
for file, handler in [('HomeView.xaml', 'InstanceTile_Click'), ('VersionsView.xaml', 'Instance_Click')]:
    tree = ET.parse(root / 'Views' / file)
    assert any(el.get('Click') == handler for el in tree.findall('.//w:Button', ns)), file
    assert not any(el.get('MouseLeftButtonUp') == handler for el in tree.iter()), file
print('PASS keyboard-operable instance cards and template contracts')

particles = (root / 'Views/HeroParticles.xaml.cs').read_text()
assert 'Canvas.SetLeft' not in particles and 'Canvas.SetTop' not in particles
assert 'Visibility = Visibility.Collapsed' not in particles
assert 'IsVisibleChanged +=' in (root / 'Helpers/AmbientClock.cs').read_text()
assert 'new AmbientClock(this' in particles
home = (root / 'Views/HomeView.xaml.cs').read_text()
assert 'UpdateHero();' in home.split('private void InstanceBox_Changed', 1)[1].split('private void Home_SizeChanged', 1)[0]
icons = ET.parse(root / 'Themes/Icons.xaml')
assert len([el for el in icons.findall('w:DrawingImage', ns) if el.get(key, '').startswith('Icon')]) == 13
print('PASS selection refresh, particle layout guards and 13 vector navigation icons')
print('Static UI checks passed. Windows layout/rendering is not exercised.')
