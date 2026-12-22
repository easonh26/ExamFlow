namespace QuizSys.Tests.Unit;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;

public sealed class UploadFileNameRuleTests
{
    [Fact]
    public void Validate_ReportsEachConfigurationProblem()
    {
        var setup = CreateSetup();

        Assert.Equal(FileNameRuleError.Empty, UploadFileNameRule.Validate("  ", setup));
        Assert.Equal(FileNameRuleError.TooLong, UploadFileNameRule.Validate("{name}" + new string('a', 80), setup));
        Assert.Equal(FileNameRuleError.InvalidCharacter, UploadFileNameRule.Validate("{name}/x", setup));
        Assert.Equal(FileNameRuleError.UnknownToken, UploadFileNameRule.Validate("{name}_{nickname}", setup));
        Assert.Equal(FileNameRuleError.UnknownToken, UploadFileNameRule.Validate("{name", setup));
        Assert.Equal(FileNameRuleError.NoFieldToken, UploadFileNameRule.Validate("固定*", setup));
        Assert.Equal(FileNameRuleError.TooManyWildcards, UploadFileNameRule.Validate("{name}*a*b*c", setup));
        Assert.Equal(FileNameRuleError.AdjacentWildcards, UploadFileNameRule.Validate("{name}**", setup));
        Assert.Equal(FileNameRuleError.FieldDisabled, UploadFileNameRule.Validate("{department}_{name}", setup));
        Assert.Equal(FileNameRuleError.FieldNotRequired, UploadFileNameRule.Validate("{name}_{className}", WithRequiredClassName(false)));
        Assert.Equal(FileNameRuleError.None, UploadFileNameRule.Validate("{className}_{name}_*", setup));
    }

    [Fact]
    public void Match_ExactPattern_NormalizesWidthCaseWhitespaceAndSeatNumbers()
    {
        var setup = CreateSetup();
        Assert.True(UploadFileNameRule.TryCreate("{className}_{name}", setup, out var rule, out _));
        var fields = new Dictionary<string, string>
        {
            ["className"] = "CSIE",
            ["name"] = "Amy",
            ["studentId"] = "00112",
            ["seatNo"] = "02"
        };

        Assert.True(rule!.IsMatch("CSIE_Amy", fields));
        Assert.True(rule.IsMatch("  ｃｓｉｅ_ＡＭＹ  ", fields));
        Assert.False(rule.IsMatch("CSIE_Amy_extra", fields));

        Assert.True(UploadFileNameRule.TryCreate("{className}   {name}", setup, out var spaceRule, out _));
        Assert.True(spaceRule!.IsMatch("CSIE Amy", fields));
        Assert.True(spaceRule.IsMatch("CSIE   Amy", fields));

        Assert.True(UploadFileNameRule.TryCreate("{seatNo}_{name}", setup, out var seatRule, out _));
        Assert.True(seatRule!.IsMatch("02_Amy", fields));
        Assert.False(seatRule.IsMatch("2_Amy", fields));

        Assert.True(UploadFileNameRule.TryCreate("{studentId}_{name}", setup, out var idRule, out _));
        Assert.True(idRule!.IsMatch("00112_Amy", fields));
        Assert.False(idRule.IsMatch("112_Amy", fields));
    }

    [Fact]
    public void Match_TreatsFieldValuesAndLiteralsLiterally()
    {
        var setup = CreateSetup();
        Assert.True(UploadFileNameRule.TryCreate("{name}.v1+", setup, out var literalRule, out _));
        var fields = new Dictionary<string, string> { ["name"] = "A.*", [".v1+"] = "x" };

        Assert.True(literalRule!.IsMatch("A.*.v1+", fields));
        Assert.False(literalRule.IsMatch("Abc.v1+", fields));
        Assert.False(literalRule.IsMatch("A.*Xv1X", fields));

        fields["name"] = "王小明";
        Assert.True(literalRule.IsMatch("王小明.v1+", fields));
        Assert.False(literalRule.IsMatch("王小明Xv1X", fields));
    }

    [Theory]
    [InlineData("{className}_{name}_*", "資工一_王小明_", true)]
    [InlineData("{className}_{name}_*", "資工一_王小明_補充1", true)]
    [InlineData("{className}_{name}_*", "資工一_王小明", false)]
    [InlineData("*_{name}", "期中_王小明", true)]
    [InlineData("*_{name}", "王小明", false)]
    [InlineData("*{name}*", "王小明作答", true)]
    [InlineData("*{name}*", "作答", false)]
    public void Match_SupportsLiteralWildcardOnly(string template, string fileName, bool expected)
    {
        var setup = CreateSetup();
        Assert.True(UploadFileNameRule.TryCreate(template, setup, out var rule, out _));
        var fields = new Dictionary<string, string> { ["className"] = "資工一", ["name"] = "王小明" };

        Assert.Equal(expected, rule!.IsMatch(fileName, fields));
    }

    [Fact]
    public void Match_RequiresReferencedFieldValues()
    {
        var setup = CreateSetup();
        UploadFileNameRule.TryCreate("{className}_{name}", setup, out var rule, out _);

        Assert.False(rule!.IsMatch("資工一_", new Dictionary<string, string> { ["className"] = "資工一", ["name"] = "" }));
        Assert.False(rule.IsMatch("資工一_王小明", new Dictionary<string, string> { ["name"] = "王小明" }));
    }

    [Fact]
    public void DescribeAndBuildExample_UseLocalizedLabelsAndValues()
    {
        var setup = CreateSetup();
        UploadFileNameRule.TryCreate("{className}_{name}_*", setup, out var rule, out _);
        var fields = new Dictionary<string, string> { ["className"] = "資工一", ["name"] = "王小明" };

        Assert.Equal("班級_姓名_*", rule!.Describe(PortalLanguages.ZhHant));
        Assert.Equal("Class_Name_*", rule.Describe(PortalLanguages.En));
        Assert.Equal("班級_姓名_*", PortalStrings.DescribeRuleTemplate(rule.Template, PortalLanguages.ZhHant));
        Assert.Equal("資工一_王小明_.pdf", rule.BuildExample(fields, ".pdf"));
        Assert.Equal("資工一_王小明.pdf", UploadFileNameRuleWith("*{className}_{name}").BuildExample(fields, "pdf"));
    }

    [Fact]
    public void TryCreate_LeavesRuleNullOnError()
    {
        var ok = UploadFileNameRule.TryCreate("{name}", CreateSetup(), out var rule, out var error);
        Assert.True(ok);
        Assert.NotNull(rule);

        var failed = UploadFileNameRule.TryCreate("{name}x", CreateSetupNoName(), out var badRule, out var badError);
        Assert.False(failed);
        Assert.Null(badRule);
        Assert.Equal(FileNameRuleError.FieldDisabled, badError);
    }

    private static UploadFileNameRule UploadFileNameRuleWith(string template)
    {
        Assert.True(UploadFileNameRule.TryCreate(template, CreateSetup(), out var rule, out _));
        return rule!;
    }

    private static ExamSetup CreateSetup()
    {
        return new ExamSetup
        {
            Fields =
            [
                new StudentFieldSetting { Key = StudentFieldKeys.Name, Enabled = true, Required = true },
                new StudentFieldSetting { Key = StudentFieldKeys.StudentId, Enabled = true, Required = true },
                new StudentFieldSetting { Key = StudentFieldKeys.SeatNo, Enabled = true, Required = true },
                new StudentFieldSetting { Key = StudentFieldKeys.Department, Enabled = false, Required = false },
                new StudentFieldSetting { Key = StudentFieldKeys.ClassName, Enabled = true, Required = true }
            ]
        };
    }

    private static ExamSetup WithRequiredClassName(bool required)
    {
        var setup = CreateSetup();
        setup.Field(StudentFieldKeys.ClassName)!.Required = required;
        return setup;
    }

    private static ExamSetup CreateSetupNoName()
    {
        var setup = CreateSetup();
        setup.Field(StudentFieldKeys.Name)!.Enabled = false;
        setup.Field(StudentFieldKeys.Name)!.Required = false;
        return setup;
    }

    private static Dictionary<string, string> WithField(
        IReadOnlyDictionary<string, string> fields,
        string key,
        string value)
    {
        var copy = new Dictionary<string, string>(fields, StringComparer.Ordinal) { [key] = value };
        return copy;
    }
}
