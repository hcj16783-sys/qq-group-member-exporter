using System.Text.RegularExpressions;

namespace QQMemberExporter;

internal static class ExportFormat
{
    public const string Header = "群名,群成员昵称,QQ号";
    public static readonly Regex QqNumberPattern = new(@"\A[1-9][0-9]{4,11}\z");

    public static string Row(string group, string name, string number)
    {
        if (!QqNumberPattern.IsMatch(number)) throw new FormatException("QQ 号格式不正确。");
        return $"{Quote(group)},{Quote(name)},{number}";
    }

    private static string Quote(string value)
    {
        // 表格软件可能把昵称当成公式。保留原有字符并为可疑开头加单引号。
        var first = value.TrimStart().FirstOrDefault();
        if (first is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠'
            || value.FirstOrDefault() is '\r' or '\n' or '\t')
            value = "'" + value;
        return '"' + value.Replace("\"", "\"\"") + '"';
    }
}
