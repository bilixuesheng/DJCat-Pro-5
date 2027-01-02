namespace DJCat.Core.Compatibility;

/// <summary>随机的伪装产品名：几个英文词拼起来，再加一位数字。不用一串乱码，那样在文件属性里反而显眼。</summary>
internal static class DisguisedName
{
    private static readonly string[] First = ["Smart", "Daily", "Bright", "Campus", "Classroom", "Easy", "Quick", "Prime", "Clear", "Focus", "Active", "Simple", "Open", "Study", "Neat"];
    private static readonly string[] Second = ["Class", "Teach", "Board", "Desk", "Study", "Learn", "Lesson", "Screen", "Note", "Slate"];
    private static readonly string[] Third = ["Helper", "Assistant", "Tool", "Box", "Hub", "Mate", "Pro", "Kit", "Suite"];

    public static string Random(string except)
    {
        while (true)
        {
            var name = $"{Pick(First)}{Pick(Second)}{(System.Random.Shared.Next(2) == 0 ? "" : Pick(Third))} {System.Random.Shared.Next(2, 10)}";
            if (name != except) return name;
        }
    }

    private static string Pick(string[] words) => words[System.Random.Shared.Next(words.Length)];
}
