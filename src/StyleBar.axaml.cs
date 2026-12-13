using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace Monocle;

/// <summary>Color, line width, undo and redo for one canvas.</summary>
public partial class StyleBar : UserControl
{
    static readonly (string Name, Color Value)[] Palette =
    [
        ("Red", Colors.Red), ("Orange", Colors.Orange), ("Yellow", Colors.Yellow), ("Green", Colors.LimeGreen),
        ("Blue", Colors.DodgerBlue), ("Purple", Colors.Purple), ("White", Colors.White), ("Black", Colors.Black),
    ];
    static readonly double[] Widths = [2, 4, 8, 16];

    public StyleBar() => InitializeComponent();

    public void Attach(AnnotationCanvas canvas)
    {
        Swatches.ItemsSource = Palette.Select(c =>
            ToolList.Choice(c.Name, new Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(c.Value), Stroke = (IBrush)App.Current!.FindResource("Dash")! })).ToList();
        WidthPicker.ItemsSource = Widths.Select(w =>
        {
            var dot = new Ellipse { Width = 3 + w, Height = 3 + w };
            dot[!Shape.FillProperty] = dot[!TextElement.ForegroundProperty];
            return ToolList.Choice($"{w} px", dot);
        }).ToList();
        Swatches.SelectionChanged += (_, _) =>
        {
            if (Swatches.SelectedIndex < 0) return;
            canvas.Color = Palette[Swatches.SelectedIndex].Value;
            if (Settings.Current.Color == Swatches.SelectedIndex) return;
            Settings.Current.Color = Swatches.SelectedIndex;
            Settings.Current.Save();
        };
        WidthPicker.SelectionChanged += (_, _) =>
        {
            if (WidthPicker.SelectedIndex < 0) return;
            canvas.Thickness = Widths[WidthPicker.SelectedIndex];
            if (Settings.Current.LineWidth == WidthPicker.SelectedIndex) return;
            Settings.Current.LineWidth = WidthPicker.SelectedIndex;
            Settings.Current.Save();
        };
        Recall();

        bool mac = OperatingSystem.IsMacOS();
        ToolTip.SetTip(UndoButton, mac ? "Undo (⌘Z)" : "Undo (Ctrl+Z)");
        ToolTip.SetTip(RedoButton, mac ? "Redo (⇧⌘Z)" : "Redo (Ctrl+Shift+Z)");
        UndoButton.Click += (_, _) => canvas.Undo();
        RedoButton.Click += (_, _) => canvas.Redo();
        void Update()
        {
            Swatches.IsEnabled = WidthPicker.IsEnabled = canvas.Image != null;
            UndoButton.IsEnabled = canvas.CanUndo;
            RedoButton.IsEnabled = canvas.CanRedo;
        }
        canvas.Changed += Update;
        Update();
    }

    /// <summary>Picks the last used color and width, which may have been chosen in another window.</summary>
    public void Recall()
    {
        Swatches.SelectedIndex = Math.Clamp(Settings.Current.Color, 0, Palette.Length - 1);
        WidthPicker.SelectedIndex = Math.Clamp(Settings.Current.LineWidth, 0, Widths.Length - 1);
    }
}
