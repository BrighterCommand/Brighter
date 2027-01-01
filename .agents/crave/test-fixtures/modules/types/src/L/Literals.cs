namespace Lit
{
    public class Host
    {
        string escaped = "class X { \" \\";
        string verbatim = @"a "" class Y";
        string raw = """
            public class Raw {
            """;
        string hole = $"{(a ? "}" : "{")}";
        string doubled = $$"""{{x}} { class Z }""";
        char brace = '{';
        char quote = '"';
    }

    public class After
    {
    }
}
