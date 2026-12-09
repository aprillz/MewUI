using System.Reflection;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Text;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// Every color a public control draws comes from one of its color properties: each is set to its own
/// marker, and a drawn color that is no marker means a color a style cannot reach.
/// </summary>
[TestClass]
public sealed class ColorPropertyCoverageTests
{
    // Controls that still draw a color no property of theirs carries; the value says where it comes from.
    private static readonly Dictionary<Type, string> _pending = new()
    {
        [typeof(ColorEditor)] = "the wheel and slider thumbs draw fixed outline colors, and the inputs take their colors from their own styles",
        [typeof(Calendar)] = "the cells and navigation buttons take their colors from their own styles, which a type rule reaches once the cell type is public",
        [typeof(DropDownButton)] = "the face part takes its disabled colors from its own style",
        [typeof(GridView)] = "the column headers take their colors from their own style",
        [typeof(NavigationView)] = "the disabled pane glyph is read from the theme",
        [typeof(NumericUpDown)] = "the spin button parts take their colors from their own style",
        [typeof(SplitButton)] = "the face parts and the separator take their colors from their own style",
    };

    // Colors a property is not expected to carry.
    private static readonly Dictionary<Type, string> _exempt = new()
    {
        [typeof(CheckBox)] = "the box and mark colors are changed by replacing the template",
        [typeof(RadioButton)] = "the circle and dot colors are changed by replacing the template",
        [typeof(Window)] = "needs a backend; covered by WindowTemplateTests",
    };

    private static IEnumerable<Type> PublicControls()
        => typeof(Control).Assembly.GetTypes()
            .Where(type => type.IsPublic
                && !type.IsAbstract
                && !type.IsGenericTypeDefinition
                && type.IsSubclassOf(typeof(Control))
                && type.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(type => type.Name, StringComparer.Ordinal);

    public static IEnumerable<object[]> CoveredControls()
        => PublicControls()
            .Where(type => !_exempt.ContainsKey(type))
            .Select(type => new object[] { type });

    public static string ControlName(MethodInfo method, object[] data)
        => $"{method.Name}({((Type)data[0]).Name})";

    [TestMethod]
    public void ListedControlsArePublicControls()
    {
        var controls = PublicControls().ToList();
        foreach (var listed in _pending.Keys.Concat(_exempt.Keys))
        {
            CollectionAssert.Contains(controls, listed, $"{listed.Name} is listed but is not a public control");
        }
    }

    [TestMethod]
    [DynamicData(nameof(CoveredControls), DynamicDataDisplayName = nameof(ControlName))]
    public void DrawnColorsComeFromColorProperties(Type controlType)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var strays = new SortedSet<string>(StringComparer.Ordinal);
        foreach (bool enabled in new[] { true, false })
        {
            foreach (var stray in Draw(controlType, enabled))
            {
                strays.Add($"{(enabled ? "enabled" : "disabled")} {stray}");
            }
        }

        if (_pending.TryGetValue(controlType, out var reason))
        {
            Assert.IsNotEmpty(strays, $"{controlType.Name} no longer draws a stray color; remove it from the pending list ({reason})");
        }
        else
        {
            Assert.IsEmpty(strays, $"{controlType.Name} draws colors no color property carries: {string.Join(", ", strays)}");
        }
    }

    private static List<string> Draw(Type controlType, bool enabled)
    {
        var control = (Control)Activator.CreateInstance(controlType)!;
        var markers = new HashSet<int>();
        int next = 1;
        foreach (var property in ColorProperties(controlType))
        {
            var marker = Color.FromRgb(0xA0, (byte)next, (byte)(0xFF - next));
            next++;
            markers.Add(Key(marker));
            control.SetValue(property, marker);
        }

        control.IsEnabled = enabled;
        control.Width = 160;
        control.Height = 120;

        var window = HeadlessWindow.Create();
        window.Content = control;
        window.PerformLayout();

        var recorder = new ColorRecordingContext();
        control.Render(recorder);

        return recorder.Colors
            .Where(color => color.A != 0 && !markers.Contains(Key(color)))
            .Select(static color => color.ToString())
            .Distinct()
            .ToList();
    }

    private static int Key(Color color) => (color.R << 16) | (color.G << 8) | color.B;

    private static IEnumerable<MewProperty<Color>> ColorProperties(Type controlType)
        => controlType
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(static field => field.FieldType == typeof(MewProperty<Color>))
            .OrderBy(static field => field.Name, StringComparer.Ordinal)
            .Select(static field => (MewProperty<Color>)field.GetValue(null)!);

    private sealed class ColorRecordingContext : NoOpGraphicsContext, IGraphicsContext
    {
        private RecordingTextContext? _text;

        public List<Color> Colors { get; } = [];

        ITextRenderContext IGraphicsContext.Text => _text ??= new RecordingTextContext(this);

        private void Add(Brush brush)
        {
            if (brush is SolidColorBrush solid)
            {
                Colors.Add(solid.Color);
            }
        }

        public override void DrawLine(Point start, Point end, Color color, double thickness = 1) => Colors.Add(color);
        public override void DrawLine(Point start, Point end, Color color, double thickness, bool pixelSnap) => Colors.Add(color);
        public override void DrawLine(Point start, Point end, Pen pen) => Add(pen.Brush);
        public override void DrawRectangle(Rect rect, Color color, double thickness = 1) => Colors.Add(color);
        public override void DrawRectangle(Rect rect, Color color, double thickness, bool strokeInset) => Colors.Add(color);
        public override void DrawRectangle(Rect rect, Pen pen) => Add(pen.Brush);
        public override void FillRectangle(Rect rect, Color color) => Colors.Add(color);
        public override void FillRectangle(Rect rect, Brush brush) => Add(brush);
        public override void DrawRoundedRectangle(Rect rect, double radiusX, double radiusY, Color color, double thickness = 1) => Colors.Add(color);
        public override void DrawRoundedRectangle(Rect rect, double radiusX, double radiusY, Color color, double thickness, bool strokeInset) => Colors.Add(color);
        public override void DrawRoundedRectangle(Rect rect, double radiusX, double radiusY, Pen pen) => Add(pen.Brush);
        public override void FillRoundedRectangle(Rect rect, double radiusX, double radiusY, Color color) => Colors.Add(color);
        public override void FillRoundedRectangle(Rect rect, double radiusX, double radiusY, Brush brush) => Add(brush);
        public override void DrawEllipse(Rect bounds, Color color, double thickness = 1) => Colors.Add(color);
        public override void DrawEllipse(Rect bounds, Color color, double thickness, bool strokeInset) => Colors.Add(color);
        public override void DrawEllipse(Rect bounds, Pen pen) => Add(pen.Brush);
        public override void FillEllipse(Rect bounds, Color color) => Colors.Add(color);
        public override void FillEllipse(Rect bounds, Brush brush) => Add(brush);
        public override void DrawPath(PathGeometry path, Color color, double thickness = 1) => Colors.Add(color);
        public override void DrawPath(PathGeometry path, Pen pen) => Add(pen.Brush);
        public override void FillPath(PathGeometry path, Color color) => Colors.Add(color);
        public override void FillPath(PathGeometry path, Color color, FillRule fillRule) => Colors.Add(color);
        public override void FillPath(PathGeometry path, Brush brush) => Add(brush);
        public override void FillPath(PathGeometry path, Brush brush, FillRule fillRule) => Add(brush);
        public override void DrawBoxShadow(Rect bounds, double cornerRadius, double blurRadius, Color shadowColor, double offsetX = 0, double offsetY = 0) => Colors.Add(shadowColor);

        private sealed class RecordingTextContext(ColorRecordingContext owner) : ITextRenderContext
        {
            public IGraphicsContext Graphics => owner;
            public void Draw(ITextLayout layout, Point origin, in TextDrawOptions options) => owner.Colors.Add(options.Foreground);
            public void DrawBackground(ITextLayout layout, Point origin, in TextDrawOptions options) { }
            public void DrawForeground(ITextLayout layout, Point origin, in TextDrawOptions options) => owner.Colors.Add(options.Foreground);
        }
    }
}
