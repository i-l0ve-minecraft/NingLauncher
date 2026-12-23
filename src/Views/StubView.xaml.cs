using System.Windows.Controls;

namespace NingLauncher.Views;

public partial class StubView : UserControl
{
    public StubView(string title)
    {
        InitializeComponent();
        TitleText.Text = title;
    }
}