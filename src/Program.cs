namespace QQMemberExporter;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        AutoOptions? options = null;
        if (args.Length > 0)
        {
            try
            {
                if (args.Length is < 3 or > 4 || !args[0].Equals("--auto", StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(args[1])) return 1;
                int? count = null;
                if (!args[2].Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    if (!int.TryParse(args[2], out var n) || n is < 1 or > 100000) return 1;
                    count = n;
                }
                var start = args.Length == 4 ? args[3].Trim() : "";
                if (start.Length > 0 && (count == null || !ExportFormat.QqNumberPattern.IsMatch(start))) return 1;
                var folder = Path.GetFullPath(args[1]);
                Directory.CreateDirectory(folder);
                var logPath = Path.Combine(folder, $"导出日志_{DateTime.Now:yyyyMMdd_HHmmss_fffffff}.log");
                options = new AutoOptions(folder, count, start, logPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return 1;
            }
        }
        try
        {
            using var form = new MainForm(options);
            Application.Run(form);
            return Environment.ExitCode;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (options == null) MessageBox.Show("无法读写本地文件，请检查目录权限。");
            return 1;
        }
    }
}
