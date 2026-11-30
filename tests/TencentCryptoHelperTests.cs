using System.Text.Json;
using System.Xml.Linq;
using GaoXinLibrary.TencentSDK.Core;
using GaoXinLibrary.TencentSDK.Wechat;
using GaoXinLibrary.TencentSDK.Wechat.Core;
using GaoXinLibrary.TencentSDK.Wechat.Models.OfficialAccount;
using GaoXinLibrary.TencentSDK.Wecom;
using GaoXinLibrary.TencentSDK.Wecom.Core;
using GaoXinLibrary.TencentSDK.Wecom.Models.Callback;
using GaoXinLibrary.TencentSDK.Wecom.Services;
using Xunit;

namespace GaoXinLibrary.TencentSDK.Tests;

public sealed class TencentCryptoHelperTests
{
    private const string Base64Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    private const string KeyPrefix42 = "abcdefghijklmnopqrstuvwxyz0123456789ABCDEF";

    [Fact]
    public void DecodeEncodingAesKey_SupportsAll64TrailingBase64CharactersAndMatchesCanonicalBytes()
    {
        for (var i = 0; i < Base64Alphabet.Length; i++)
        {
            var key = KeyPrefix42 + Base64Alphabet[i];
            var canonicalKey = KeyPrefix42 + Base64Alphabet[i & ~3];

            var decoded = TencentCryptoHelper.DecodeEncodingAesKey(key);
            var canonicalDecoded = Convert.FromBase64String(canonicalKey + "=");

            Assert.Equal(32, decoded.Length);
            Assert.Equal(canonicalDecoded, decoded);

#if !NET11_0_OR_GREATER
            Assert.Equal(Convert.FromBase64String(key + "="), decoded);
#else
            if ((i & 3) != 0)
                Assert.Throws<FormatException>(() => Convert.FromBase64String(key + "="));
#endif
        }
    }

    [Theory]
    [InlineData('A', 'A')] // low 2 bits = 00
    [InlineData('B', 'A')] // low 2 bits = 01
    [InlineData('C', 'A')] // low 2 bits = 10
    [InlineData('D', 'A')] // low 2 bits = 11
    [InlineData('9', '8')] // low 2 bits = 01 (digit)
    [InlineData('z', 'w')] // low 2 bits = 11 (lowercase)
    [InlineData('/', '8')] // low 2 bits = 11 (symbol)
    public void WechatOfficialClient_WithNonCanonicalEncodingAesKey_RoundTripsAndInteroperatesWithCanonicalKey(
        char actualLastChar,
        char canonicalLastChar)
    {
        const string appId = "wx1234567890abcdef";
        const string token = "wechat-callback-token";
        const string timestamp = "1750000000";
        const string nonce = "nonce-wechat";

        var nonCanonicalKey = KeyPrefix42 + actualLastChar;
        var canonicalKey = KeyPrefix42 + canonicalLastChar;

        using var client = WechatOfficialClient.Create(new WechatOfficialOptions
        {
            AppId = appId,
            AppSecret = "app-secret",
            CallbackToken = token,
            CallbackEncodingAesKey = nonCanonicalKey
        });

        var canonicalCrypto = new WechatCryptoHelper(token, canonicalKey, appId);

        var echoCipher = canonicalCrypto.Encrypt("wechat-echostr");
        var echoSignature = canonicalCrypto.ComputeSignature(timestamp, nonce, echoCipher);
        Assert.Equal("wechat-echostr", client.Callback.VerifyUrlEncrypted(echoSignature, timestamp, nonce, echoCipher));

        var encryptedEnvelope = canonicalCrypto.EncryptReply("""
            <xml>
                <ToUserName><![CDATA[gh_official]]></ToUserName>
                <FromUserName><![CDATA[oUserOpenId]]></FromUserName>
                <CreateTime>1750000000</CreateTime>
                <MsgType><![CDATA[text]]></MsgType>
                <Content><![CDATA[hello net11]]></Content>
                <MsgId>1234567890123456</MsgId>
            </xml>
            """, timestamp, nonce);
        var signature = XElement.Parse(encryptedEnvelope).Element("MsgSignature")!.Value;

        var message = Assert.IsType<OfficialCallbackTextMessage>(
            client.Callback.DecryptAndParse(signature, timestamp, nonce, encryptedEnvelope));
        Assert.Equal("hello net11", message.Content);
        Assert.Equal(1234567890123456L, message.MsgId);

        var replyEnvelope = client.Callback.EncryptReply("<xml><Content><![CDATA[reply]]></Content></xml>", timestamp, nonce);
        var replySignature = XElement.Parse(replyEnvelope).Element("MsgSignature")!.Value;
        Assert.Equal("<xml><Content><![CDATA[reply]]></Content></xml>",
            canonicalCrypto.DecryptMessage(replySignature, timestamp, nonce, replyEnvelope));
    }

    [Theory]
    [InlineData('B', 'A')]
    [InlineData('C', 'A')]
    [InlineData('D', 'A')]
    public void WecomClientAndSmartRobot_WithNonCanonicalEncodingAesKey_RoundTripsAndInteroperates(
        char actualLastChar,
        char canonicalLastChar)
    {
        const string corpId = "ww1234567890";
        const string token = "wecom-callback-token";
        const string timestamp = "1750000001";
        const string nonce = "nonce-wecom";

        var nonCanonicalKey = KeyPrefix42 + actualLastChar;
        var canonicalKey = KeyPrefix42 + canonicalLastChar;

        using var client = WecomClient.Create(new WecomOptions
        {
            CorpId = corpId,
            CorpSecret = "corp-secret",
            CallbackToken = token,
            CallbackEncodingAesKey = nonCanonicalKey
        });

        var callback = Assert.IsType<CallbackService>(client.Callback);
        var canonicalCrypto = new WecomCryptoHelper(token, canonicalKey, corpId);

        var echoCipher = canonicalCrypto.Encrypt("wecom-echostr");
        var echoSignature = canonicalCrypto.ComputeSignature(timestamp, nonce, echoCipher);
        Assert.Equal("wecom-echostr", callback.VerifyUrl(echoSignature, timestamp, nonce, echoCipher));

        var replyEnvelope = callback.EncryptReply("""
            <xml>
                <ToUserName><![CDATA[ww1234567890]]></ToUserName>
                <FromUserName><![CDATA[zhangsan]]></FromUserName>
                <CreateTime>1750000001</CreateTime>
                <MsgType><![CDATA[text]]></MsgType>
                <Content><![CDATA[hello wecom]]></Content>
                <MsgId>9876543210</MsgId>
                <AgentID>1000002</AgentID>
            </xml>
            """, timestamp, nonce);
        var replySignature = XElement.Parse(replyEnvelope).Element("MsgSignature")!.Value;
        var parsed = Assert.IsType<CallbackTextMessage>(
            callback.DecryptAndParse(replySignature, timestamp, nonce, replyEnvelope));
        Assert.Equal("hello wecom", parsed.Content);

        var smartRobotOptions = new WecomOptions
        {
            CorpId = corpId,
            CorpSecret = "corp-secret",
            CallbackToken = token,
            CallbackEncodingAesKey = nonCanonicalKey
        };
        using var httpClient = new HttpClient(new EmptyHandler());
        var smartRobot = new SmartRobotService(
            new WecomHttpClient(httpClient, new GaoXinLibrary.TencentSDK.Wecom.Core.AccessTokenProvider(smartRobotOptions, httpClient), smartRobotOptions),
            smartRobotOptions,
            httpClient);

        var canonicalApiCrypto = WecomCryptoHelper.CreateForSmartRobot(token, canonicalKey);
        var apiCipher = canonicalApiCrypto.Encrypt(JsonSerializer.Serialize(new
        {
            msgid = "m1",
            aibotid = "bot1",
            msgtype = "text",
            text = new { content = "hi bot" }
        }));
        var apiSignature = canonicalApiCrypto.ComputeSignature(timestamp, nonce, apiCipher);
        var apiCallback = smartRobot.DecryptApiCallback(
            apiSignature,
            timestamp,
            nonce,
            JsonSerializer.Serialize(new { encrypt = apiCipher }));
        Assert.Equal("bot1", apiCallback.BotId);
        Assert.Equal("hi bot", apiCallback.Payload!["text"].GetProperty("content").GetString());
    }

    [Fact]
    public void DecodeEncodingAesKey_TrimsSurroundingWhitespace()
    {
        var key = KeyPrefix42 + "B";
        var withWhitespace = $"  {key}\r\n";

        Assert.Equal(
            TencentCryptoHelper.DecodeEncodingAesKey(key),
            TencentCryptoHelper.DecodeEncodingAesKey(withWhitespace));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789ABCDEF")] // 42 chars
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789ABCDEFA=")] // 44 chars with '='
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789ABC")] // 39 chars (would decode to 29 bytes)
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789ABCDEF!")] // invalid trailing char
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789ABCDEF=")] // '=' at index 42
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789ABCDEF-")] // URL-safe base64 char
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789ABCDEF_")] // URL-safe base64 char
    [InlineData("!bcdefghijklmnopqrstuvwxyz0123456789ABCDEFA")] // invalid char in prefix
    [InlineData("=bcdefghijklmnopqrstuvwxyz0123456789ABCDEFA")] // '=' in prefix
    [InlineData("abcdefghijklmnopqrstu vwxyz0123456789ABCDEFB")] // embedded space (length 44 -> wrong len)
    [InlineData("abcdefghijklmnopqrstu wxyz0123456789ABCDEFB")] // embedded space (length 43)
    public void Constructor_WithInvalidEncodingAesKey_ThrowsFormatException(string invalidKey)
    {
        Assert.Throws<FormatException>(() => new WechatCryptoHelper("token", invalidKey, "wx_app_id"));
        Assert.Throws<FormatException>(() => new WecomCryptoHelper("token", invalidKey, "ww_corp_id"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithNullOrWhiteSpaceEncodingAesKey_ThrowsArgumentException(string? emptyKey)
    {
        Assert.ThrowsAny<ArgumentException>(() => new WechatCryptoHelper("token", emptyKey!, "wx_app_id"));
    }

    private sealed class EmptyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }
}
