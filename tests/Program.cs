using QQMemberExporter;
using System.Drawing.Imaging;

internal static class Program
{
    private static int checks;
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        Console.WriteLine($"OK {++checks}  {label}");
    }

    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Check(ExportFormat.Header == "群名,群成员昵称,QQ号", "CSV header");
        Check(ExportFormat.Row("合唱团", "A,\"B\"", "12345") == "\"合唱团\",\"A,\"\"B\"\"\",12345", "CSV escaping");
        Check(ExportFormat.Row("A", " 雨\n点", "12345").Contains("\" 雨\n点\""), "multiline nickname");
        foreach (var text in new[] { "=1+2", " +1", "-2", "@A", "\tB", "＝A" })
            Check(ExportFormat.Row("A", text, "12345").Contains("\"'" + text + "\""), "formula guard");
        foreach (var text in new[] { "1234", "012345", "1234567890123", "12345\n", "=12345" })
            Check(!ExportFormat.QqNumberPattern.IsMatch(text), "invalid ID rejected");

        var items = new List<(string, Rectangle)>
        {
            ("群昵称", new(0, 0, 60, 20)), ("小树", new(80, 1, 80, 20)),
            ("QQ号：", new(0, 40, 60, 20)), ("12345", new(80, 42, 80, 20)),
            ("99999", new(0, 100, 80, 20))
        };
        var card = MainForm.ParseCardText(items);
        Check(card?.Number == "12345" && card.Nickname == "小树", "matching row and nickname");
        items.RemoveAt(2);
        Check(MainForm.ParseCardText(items)?.Number == null, "ignore unlabelled digits");
        items.Add(("QQ 号：12345", new(0, 130, 130, 20)));
        Check(MainForm.ParseCardText(items)?.Number == "12345", "inline label");

        using var form = new MainForm();
        static IEnumerable<Control> All(Control root) =>
            root.Controls.Cast<Control>().SelectMany(child => All(child).Prepend(child));
        var controls = All(form).ToArray();
        var count = controls.OfType<NumericUpDown>().Single();
        var all = controls.OfType<CheckBox>().Single();
        Check(count.Value == 5 && count.Enabled && !all.Checked, "trial defaults");
        all.Checked = true;
        Check(!count.Enabled, "read-to-end disables count");
        all.Checked = false;
        Check(count.Enabled, "limited mode restored");
        if (args is ["--preview", var path])
        {
            var folder = controls.OfType<TextBox>().Single(t => t.ReadOnly && !t.Multiline);
            folder.Text = @"D:\Demo\名单";
            form.ShowInTaskbar = false;
            form.Opacity = 0;
            form.Show();
            form.PerformLayout();
            foreach (var field in controls.OfType<TextBox>()) field.DeselectAll();
            count.Select(0, 0);
            using var bitmap = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
            bitmap.Save(path, ImageFormat.Png);
        }
        Console.WriteLine($"{checks} checks passed. No QQ session used.");
    }
}
