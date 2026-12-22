using System.Text.Json.Nodes;

namespace UltraNote.Bridge.Tests;

public class BridgeCodecTests
{
    [Fact]
    public void Messages_match_the_shared_vectors()
    {
        foreach (var item in Vectors.Load("messages").Items("cases"))
        {
            var name = item.Text("name");
            try
            {
                var message = BridgeCodec.Decode(item.Text("json"));
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse(BridgeCodec.Encode(message)), item["decoded"]), name);
            }
            catch (BridgeCodecException exception)
            {
                var kind = exception.Error switch
                {
                    BridgeCodecError.Malformed => "malformed",
                    BridgeCodecError.UnsupportedVersion => "unsupportedVersion",
                    _ => "unknownType",
                };
                Assert.True(kind == (string?)item["error"], name);
                Assert.True(item["detail"] is null || exception.Detail == item.Text("detail"), $"{name}: {exception.Detail}");
            }
        }
    }

    public static TheoryData<EditorMessage> EveryMessage =>
    [
        new ReadyMessage(EditorMode.Export),
        new ContentChangedMessage("id", 7, "ação\n| a | b |\n"),
        new OpenLinkMessage("mailto:someone@example.com"),
        new LogMessage(LogLevel.Warn, "careful"),
        new SaveAttachmentMessage("a.png", "image/png", "AAE="),
        new PickImageMessage(),
        new AIAskMessage("r1", "tighten") { Action = "translate", Language = "Portuguese", Selection = "**Hi**", Note = "# N", FollowUp = true },
        new AICancelMessage("r1"),
        new AIResetMessage(),
        new AIOpenSettingsMessage(),
    ];

    [Theory]
    [MemberData(nameof(EveryMessage), DisableDiscoveryEnumeration = true)]
    public void Encode_and_decode_round_trip(EditorMessage message) => Assert.Equal(message, BridgeCodec.Decode(BridgeCodec.Encode(message)));

    [Fact]
    public void Encodes_the_documented_envelope() => Assert.Equal(
        """{"payload":{"mode":"edit"},"type":"ready","v":1}""", BridgeCodec.Encode(new ReadyMessage(EditorMode.Edit)));

    [Fact]
    public void A_lone_surrogate_is_malformed_and_never_another_exception()
    {
        var json = """{"v":1,"type":"contentChanged","payload":{"noteId":"a","revision":1,"markdown":"\ud800"}}""";
        Assert.Equal(BridgeCodecError.Malformed, Assert.Throws<BridgeCodecException>(() => BridgeCodec.Decode(json)).Error);
    }

    [Theory]
    [InlineData("7.0", 7)]
    [InlineData("1e3", 1000)]
    public void A_whole_number_is_an_integer_however_it_is_written(string number, long expected)
    {
        var message = BridgeCodec.Decode($$$"""{"v":1.0,"type":"contentChanged","payload":{"noteId":"a","revision":{{{number}}},"markdown":""}}""");
        Assert.Equal(new ContentChangedMessage("a", expected, ""), message);
    }

    [Fact]
    public void A_bad_payload_still_tells_its_type()
    {
        const string json = """{"v":1,"type":"contentChanged","payload":{"noteId":"n","revision":1,"markdown":"\ud83d"}}""";
        Assert.Equal("contentChanged", Assert.Throws<BridgeCodecException>(() => BridgeCodec.Decode(json)).MessageType);
        Assert.Null(Assert.Throws<BridgeCodecException>(() => BridgeCodec.Decode("{}")).MessageType);
    }

    [Fact]
    public void A_fraction_is_not() => Assert.Throws<BridgeCodecException>(
        () => BridgeCodec.Decode("""{"v":1,"type":"contentChanged","payload":{"noteId":"a","revision":1.5,"markdown":""}}"""));

    [Fact]
    public void Attachment_reply_is_an_object_with_the_path() =>
        Assert.Equal("""{"path":"attachments/a ção.png"}""", AttachmentReply.Json("attachments/a ção.png"));

    [Fact]
    public void Entry_urls_match_the_contract()
    {
        Assert.Equal("https://editor.ultranote/index.html", BridgeContract.EntryUrl(EditorMode.Edit));
        Assert.Equal("https://editor.ultranote/index.html?mode=export", BridgeContract.EntryUrl(EditorMode.Export));
    }
}
