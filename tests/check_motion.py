"""Static animation wiring checks; not a substitute for rendering/input tests on Windows."""
from pathlib import Path
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
wpf = "{http://schemas.microsoft.com/winfx/2006/xaml/presentation}"
x = "{http://schemas.microsoft.com/winfx/2006/xaml}"
helpers = "{clr-namespace:NingLauncher.Helpers}"
controls = "{clr-namespace:NingLauncher.Controls}"
passed = 0

def check(name, condition):
    global passed
    assert condition, name
    passed += 1
    print("PASS", name)

def named(tree, name):
    return next(e for e in tree.iter() if e.get(x + "Name") == name)

app = ET.parse(root / "src/App.xaml")
main = ET.parse(root / "src/MainWindow.xaml")
home = ET.parse(root / "src/Views/HomeView.xaml")
versions = ET.parse(root / "src/Views/VersionsView.xaml")
check("Page and modal use transition hosts", all(named(main, name).tag == controls + "TransitionHost" for name in ("PageHost", "ModalContent")))
check("Dialog has its own entrance", named(main, "ModalContent").get("Entrance") == "Dialog")
check("Transition template owns its surface", named(app, "PART_Surface").tag == wpf + "Border")
check("Three shared button templates have feedback", sum(e.get(helpers + "Motion.Feedback") == "True" for e in app.iter()) == 3)
outer = main.getroot().find(wpf + "Grid")
check("Modal is outside blurred shell", named(main, "ShellLayer") in list(outer) and named(main, "ModalOverlay") in list(outer))
check("Tab stays in modal", named(main, "ModalOverlay").get("KeyboardNavigation.TabNavigation") == "Cycle")
check("Status has reversible toast motion", all(call in (root / "src/MainWindow.xaml.cs").read_text() for call in ("NoticeMotion.Show(BottomBar)", "NoticeMotion.Hide(BottomBar)")))
check("Four home sections have entrances", sum(e.get(helpers + "Motion.Entrance") == "Card" for e in home.iter()) == 4)
check("Library uses stable item indices", named(versions, "InstanceList").get("AlternationCount") == "2147483647")
check("Instance cards bind their stagger index", any(e.get("Property") == "helpers:Motion.StaggerIndex" and "AlternationIndex" in e.get("Value", "") for e in versions.iter()))
source = (root / "src/Helpers/Motion.cs").read_text()
check("Windows accessibility settings are observed", all(s in source for s in ("SystemParameters.ClientAreaAnimation", "SystemParameters.HighContrast")))
check("Settings subscriptions have removal paths", source.count("SystemParameters.StaticPropertyChanged +=") == source.count("SystemParameters.StaticPropertyChanged -=") == 3)
check("Animations use replace, not compose", "HandoffBehavior.SnapshotAndReplace" in source and "HandoffBehavior.Compose" not in source)
check("Animations settle without persistent clocks", "FillBehavior = FillBehavior.Stop" in source and "FillBehavior.HoldEnd" not in source)
check("No layout or looping animation", all(s not in source for s in ("LayoutTransformProperty", "WidthProperty", "HeightProperty", "RepeatBehavior", "DispatcherTimer", "CompositionTarget.Rendering")))
check("Device pixels include UI zoom and monitor DPI", "TransformToAncestor" in source and "TransformToDevice" in source)
check("No network or data access in animation code", all(s not in source for s in ("HttpClient", "WebSocket", "File.Write", "Process.Start")))
check("Backdrop tracks DPI and rendering tier changes", all(s in source for s in ("_window.DpiChanged +=", "_window.DpiChanged -=", "RenderCapability.TierChanged +=", "RenderCapability.TierChanged -=")))
main_cs = (root / "src/MainWindow.xaml.cs").read_text()
check("Close immediately clears modal blur", "Motion.SetModalBackdrop(ShellLayer, false);" in main_cs)
check("Underlying controls disabled only during modal", "ShellLayer.IsEnabled = false;" in main_cs and "ShellLayer.IsEnabled = true;" in main_cs)
check("Modal restores keyboard focus", "_modalReturnFocus" in main_cs and "target.Focus();" in main_cs)
print(f"{passed}/{passed} static motion checks passed; no WPF runtime executed.")
