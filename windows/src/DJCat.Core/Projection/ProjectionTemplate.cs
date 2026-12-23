namespace DJCat.Core.Projection;

/// <summary>「导入」里现成的开头。</summary>
public sealed record ProjectionTemplate(string Name, string Title, string Markdown, string Plain)
{
    public static readonly ProjectionTemplate[] All =
    [
        new("中午作业模板", "今日中午作业", "**【数学】**\n- \n---\n**⚠️请值日人员到卫生区打扫⚠️**", "【数学】\n  -\n\n【 ⚠️请值日人员到卫生区打扫⚠️ 】"),
        new("晚辅导作业模板", "今日晚辅导作业", "**【语文】**\n- \n\n**【英语】**\n- \n\n**【物理】**\n- ", "【语文】\n  -\n\n【英语】\n  -\n\n【物理】\n  -"),
    ];

    public ProjectionSnapshot Fill(bool isMarkdown) => new(Title, isMarkdown ? Markdown : Plain, isMarkdown);
}
