using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace Monocle;

/// <summary>The annotation tools as icons. Used in the window and on the screen.</summary>
public class ToolList : ListBox
{
    protected override Type StyleKeyOverride => typeof(ListBox);

    public void Attach(AnnotationCanvas canvas)
    {
        ItemsSource = Enum.GetValues<Tool>().Where(t => t != Tool.None).Select(t => Choice(t == Tool.Move ? "Move a drawing, or remove it with Delete" : t.ToString(),
            new Avalonia.Controls.Shapes.Path { Classes = { "icon" }, Data = (Geometry)App.Current!.FindResource(t == Tool.Line ? "LineTool" : t.ToString())! }, t)).ToList();
        SelectionChanged += (_, _) =>
        {
            canvas.Tool = (SelectedItem as ListBoxItem)?.Tag as Tool? ?? Tool.None;
            if (canvas.Tool is Tool.None or Tool.Move || canvas.Tool == Settings.Current.Tool) return; // a new screenshot has nothing to move
            Settings.Current.Tool = canvas.Tool;
            Settings.Current.Save();
        };
        Recall();
    }

    /// <summary>Picks the last used tool, which may have been chosen in another window.</summary>
    public void Recall() => SelectedIndex = (int)Settings.Current.Tool - 1;

    public static ListBoxItem Choice(string name, object content, object? tag = null)
    {
        var item = new ListBoxItem { Content = content, Tag = tag };
        ToolTip.SetTip(item, name);
        AutomationProperties.SetName(item, name);
        return item;
    }
}
