using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

static class InfoPanel
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly string[] Names = { "Expand info panel", "Set info panel to medium height", "Collapse info panel" };
    static int assertions;

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Check(!Environment.Is64BitProcess, "x86 process");
        using (var screen = Graphics.FromHwnd(IntPtr.Zero))
            Console.WriteLine("Windows session DPI: {0}", screen.DpiX);
        var main = Assembly.LoadFrom(Path.GetFullPath(args[0])).GetType("Ember_Media_Manager.frmMain", true);
        using (var window = (Form)Activator.CreateInstance(main))
        using (var tips = new ToolTip())
        {
            Button[] buttons = { Control<Button>(window, "btnUp"), Control<Button>(window, "btnMid"), Control<Button>(window, "btnDown") };
            var panel = Control<Panel>(window, "pnlInfoPanel");
            Check(buttons.All(button => button.Parent == panel && button.Anchor == (AnchorStyles.Top | AnchorStyles.Right)
                    && !button.TabStop), "common parent, anchor and tab behavior");
            Check(buttons.Select(button => button.Bounds).SequenceEqual(new Rectangle[]
            {
                new Rectangle(829, 1, 30, 22), new Rectangle(861, 1, 30, 22), new Rectangle(892, 1, 30, 22)
            }), "original layout at design DPI");

            var theme = main.GetField("currThemeType", Members);
            theme.SetValue(window, Enum.Parse(theme.FieldType, "Movie"));
            main.GetMethod("InfoPanel_Move", Members).Invoke(window, null);
            var click = typeof(Button).GetMethod("OnClick", Members);
            Check(panel.Height == 32 && !buttons[2].Enabled, "collapsed height and disabled control");
            for (int index = 0; index < buttons.Length; index++)
            {
                click.Invoke(buttons[index], new object[] { EventArgs.Empty });
                int[] heights = { 500, 280, 32 };
                Check(panel.Height == heights[index], "click preserves the selected panel height");
                Check(buttons.Select(button => button.Enabled).SequenceEqual(Enumerable.Range(0, 3).Select(i => i != index)),
                      "only the active size is disabled");
            }

            main.GetMethod("LocalizeInfoPanelButtons", Members).Invoke(window, new object[] { tips });
            for (int i = 0; i < buttons.Length; i++)
            {
                Check(buttons[i].Text.Length == 0, "no legacy glyph rendered");
                Check(buttons[i].AccessibilityObject.Name == Names[i] && tips.GetToolTip(buttons[i]) == Names[i],
                      "accessible name and matching tooltip");
            }

            using (var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(240, 50) })
            using (var montage = new Bitmap(630, 255))
            using (var graphics = Graphics.FromImage(montage))
            using (var label = new Font("Segoe UI", 9))
            {
                graphics.Clear(SystemColors.Window);
                host.CreateControl();
                foreach (var button in buttons) host.Controls.Add(button);
                int y = 10;
                int baseInk = 0;
                foreach (int dpi in new[] { 96, 120, 144, 192 })
                {
                    float scale = dpi / 96f;
                    var size = new Size((int)Math.Round(30 * scale), (int)Math.Round(22 * scale));
                    graphics.DrawString((dpi * 100 / 96) + "%", label, SystemBrushes.WindowText, 8, y + 8);
                    int[] enabledInk = new int[3];
                    for (int disabled = 0; disabled < 3; disabled++)
                    {
                        int x = 54 + disabled * 185;
                        for (int i = 0; i < buttons.Length; i++)
                        {
                            var button = buttons[i];
                            button.Size = size;
                            button.Enabled = i != disabled;
                            using (var frame = new Bitmap(size.Width, size.Height))
                            {
                                frame.SetResolution(dpi, dpi);
                                button.DrawToBitmap(frame, new Rectangle(Point.Empty, size));
                                Check(button.ClientSize == size, "WinForms rendered at the requested dimensions");
                                var ink = button.Enabled ? button.ForeColor : SystemColors.GrayText;
                                int count = CountInk(frame, ink);
                                Check(count > 4, "visible glyph in expected enabled or disabled system color");
                                Check(!Near(frame.GetPixel(4, 4), ink) && !Near(frame.GetPixel(size.Width - 5, size.Height - 5), ink),
                                      "glyph clear of button corners");
                                if (button.Enabled) enabledInk[i] = count;
                                var target = new Rectangle(x + i * (size.Width + 1), y, size.Width, size.Height);
                                graphics.DrawImage(frame, target, 0, 0, size.Width, size.Height, GraphicsUnit.Pixel);
                            }
                        }
                    }
                    Check(enabledInk[0] > enabledInk[1] && enabledInk[1] > enabledInk[2], "distinct expanded, medium and collapsed artwork");
                    if (dpi == 96) baseInk = enabledInk[0];
                    if (dpi == 192) Check(enabledInk[0] > 2 * baseInk, "glyph grows with the button at 200%");
                    Console.WriteLine("{0}% at {1} DPI: {2} x {3} control, all three disabled states rendered", dpi * 100 / 96, dpi, size.Width, size.Height);
                    y += 60;
                }
                montage.Save(Path.GetFullPath(args[1]), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        Console.WriteLine("Passed {0} assertions.", assertions);
    }

    static T Control<T>(Form form, string name) where T : Control
    {
        return (T)form.Controls.Find(name, true).Single();
    }

    static int CountInk(Bitmap frame, Color ink)
    {
        int count = 0;
        for (int y = frame.Height / 4; y < 3 * frame.Height / 4 + 1; y++)
            for (int x = frame.Width / 4; x < 3 * frame.Width / 4 + 1; x++)
                if (Near(frame.GetPixel(x, y), ink)) count++;
        return count;
    }

    static bool Near(Color actual, Color expected)
    {
        return Math.Abs(actual.R - expected.R) + Math.Abs(actual.G - expected.G) + Math.Abs(actual.B - expected.B) < 24;
    }

    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        assertions++;
    }
}
