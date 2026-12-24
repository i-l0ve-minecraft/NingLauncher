"""Static wiring checks; functional WPF checks live in InteractionWindowsRegression."""
from pathlib import Path
import xml.etree.ElementTree as ET
p=Path(__file__).resolve().parents[1]/'src'
w='{http://schemas.microsoft.com/winfx/2006/xaml/presentation}'; x='{http://schemas.microsoft.com/winfx/2006/xaml}'
read=lambda f:(p/f).read_text()
named=lambda tree,name:next(e for e in tree.iter() if e.get(x+'Name')==name)
count=0
def check(name,good):
 global count
 assert good,name
 count+=1; print('PASS',name)
main=ET.parse(p/'MainWindow.xaml'); app=ET.parse(p/'App.xaml'); root=main.getroot().find(w+'Grid')
maincs=read('MainWindow.xaml.cs')
check('header spans both columns', named(main,'HeaderBand').get('Grid.ColumnSpan')=='2')
check('rail cannot cover header',named(main,'NavigationRail').get('Background')=='Transparent' and 'NavigationRailBackdrop.Margin = new Thickness(0, HeaderBand.Height, 0, 0);' in maincs)
check('header tracks UI scale','HeaderBand.Height = 64 * scale + 1;' in maincs)
check('logo hides rail and restore control is provided','_navigationHidden = !_navigationHidden' in maincs and '_navigationHidden ? 0' in maincs and named(main,'RestoreNavigation').get('Click')=='Logo_Click')
check('foreground particles are above modal and notice',named(main,'ForegroundParticles') in list(root) and int(named(main,'ForegroundParticles').get('Panel.ZIndex'))>int(named(main,'ModalOverlay').get('Panel.ZIndex')))
check('particles do not intercept clicks',named(main,'ForegroundParticles').get('IsHitTestVisible')=='False')
popup=named(app,'PART_Popup')
check('dropdown has its own particle layer',any('HeroParticles' in e.tag and e.get('IsHitTestVisible')=='False' for e in popup.iter()))
check('popup particles follow current theme','Application.Current.Resources["ForegroundParticleMode"] = ambient.Particles;' in maincs)
check('toast is bottom right card',all(named(main,'BottomBar').get(k)==v for k,v in [('HorizontalAlignment','Right'),('VerticalAlignment','Bottom'),('Width','420')]))
check('toast stays disabled under modal','BottomBar.IsEnabled = false;' in maincs and 'BottomBar.IsEnabled = true;' in maincs)
check('toast can enter and leave','NoticeMotion.Show(BottomBar)' in maincs and 'NoticeMotion.Hide(BottomBar)' in maincs)
check('six settings tabs',len(ET.parse(p/'Views/SettingsView.xaml').findall('.//'+w+'TabItem'))==6)
check('save action remains outside tabs',all(e.get('Click')!='Save_Click' for t in ET.parse(p/'Views/SettingsView.xaml').findall('.//'+w+'TabItem') for e in t.iter()))
check('marketing slogan removed','в один клик' not in read('Views/HomeView.xaml')+read('Views/HomeView.xaml.cs'))
check('rounded home tiles','LibraryTileButton' in read('Views/HomeView.xaml') and 'CornerRadius="20"' in read('App.xaml'))
check('stable hover moves only child','_surface.RenderTransform = _shift' in read('Helpers/HoverLift.cs') and '_hitArea.RenderTransform =' not in read('Helpers/HoverLift.cs'))
for file in ('Controls/PlayerCard.xaml','Views/PlayerModalView.xaml'):
 check(file+' uses perspective not skew','controls:PerspectiveCard' in read(file) and 'SkewTransform' not in read(file))
check('both 3D axes implemented','new Vector3D(1, 0, 0)' in read('Controls/PerspectiveCard.cs') and 'new Vector3D(0, 1, 0)' in read('Controls/PerspectiveCard.cs'))
check('editable text keeps native scrolling','System.Windows.Controls.Primitives.TextBoxBase' in read('Helpers/SmoothScroll.cs'))
check('pixel scroll preserves virtualization','if (_scroll.CanContentScroll) return;' in read('Helpers/SmoothScroll.cs'))
check('skin upload no PUT or data URL','HttpMethod.Put' not in read('Services/OfficialSkinService.cs') and 'data:image' not in read('Services/OfficialSkinService.cs'))
check('skin validates selected account','account.Uuid.Replace' in read('Services/OfficialSkinService.cs'))
check('achievements have separate navigation','NavAchievements.IsChecked' in maincs and 'Достижения' in read('MainWindow.xaml'))
check('achievements query implemented authenticated endpoint', 'achievements/my?limit=60' in read('Views/AchievementsView.xaml.cs'))
check('no local achievement inference', all(s not in read('Views/AchievementsView.xaml.cs') for s in ('File.Read','Directory.Enumerate')))
check('server unavailable is not an empty archive', 'Это не означает, что достижений нет' in read('Views/AchievementsView.xaml.cs'))
print(f'{count}/{count} interaction wiring checks passed; no Windows rendering executed.')
