using LightIme.Models;
using LightIme.WordEngine;
using Xunit;

namespace LightIme.Tests;

public sealed class CloudParserTests
{
    [Fact]
    public void ParseBaidu_ExtractsWordsAndMatchedLength()
    {
        string payload = """
        {"status":"T","result":[[["人工智能",13,{"pinyin":"ren'gong'zhi'neng"}],["人工",7,{}]],"rengongzhineng"]}
        """;

        var list = CloudLexiconClient.ParseResponse(payload, "rengongzhineng", CloudProviderType.Baidu);
        Assert.Equal(2, list.Count);
        Assert.Equal("人工智能", list[0].Word);
        Assert.Equal(13, list[0].MatchedLength);
        Assert.Equal("人工", list[1].Word);
        Assert.Equal(7, list[1].MatchedLength);
    }

    [Fact]
    public void ParseGoogle_ExtractsWordsAndMatchedLength()
    {
        string payload = """
        ["SUCCESS",[["nihao",["你好","拟好","倪浩"],[],{"matched_length":[5,5,5]}]]]
        """;

        var list = CloudLexiconClient.ParseResponse(payload, "nihao", CloudProviderType.Google);
        Assert.Equal(3, list.Count);
        Assert.Equal("你好", list[0].Word);
        Assert.Equal(5, list[0].MatchedLength);
        Assert.Equal("拟好", list[1].Word);
    }

    [Fact]
    public void ParseCustom_SupportsSimpleStringArrayAndCandidatesObject()
    {
        var arr = CloudLexiconClient.ParseResponse("""["自定义词一","自定义词二"]""", "zdy", CloudProviderType.Custom);
        Assert.Equal(2, arr.Count);
        Assert.Equal("自定义词一", arr[0].Word);

        var obj = CloudLexiconClient.ParseResponse("""{"candidates":[{"word":"高亮热词","matchedLength":3}]}""", "glrc", CloudProviderType.Custom);
        Assert.Single(obj);
        Assert.Equal("高亮热词", obj[0].Word);
        Assert.Equal(3, obj[0].MatchedLength);
    }
}
