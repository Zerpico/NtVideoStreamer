using FluentAssertions;
using NtStreamer.Http.Controllers;

namespace Http.Tests;

public class ChannelNameRuleTests
{
    [Theory]
    [InlineData("cam1")]
    [InlineData("Office_Camera-2")]
    [InlineData("a")]
    [InlineData("new-year")]
    public void AllowedName_IsAccepted(string name)
    {
        ChannelNameRule.Validate(name).Should().BeNull();
    }

    [Fact]
    public void NameOfMaxLength_IsAccepted()
    {
        ChannelNameRule.Validate(new string('a', ChannelNameRule.MaxLength)).Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("камера")]
    [InlineData("my cam")]
    [InlineData("a/b")]
    [InlineData("cam.1")]
    [InlineData("..")]
    [InlineData("cam%20")]
    public void ForbiddenName_IsRejected(string name)
    {
        ChannelNameRule.Validate(name).Should().NotBeNull();
    }

    [Fact]
    public void TooLongName_IsRejected()
    {
        ChannelNameRule.Validate(new string('a', ChannelNameRule.MaxLength + 1)).Should().NotBeNull();
    }

    [Theory]
    [InlineData("new")]
    [InlineData("EDIT")]
    public void ReservedName_IsRejected(string name)
    {
        ChannelNameRule.Validate(name).Should().Contain("зарезервировано");
    }
}
