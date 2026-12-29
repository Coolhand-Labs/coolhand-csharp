using System.Net;
using CoolhandLabs.Models;
using CoolhandLabs.Services;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

/// <summary>Coolhand API responses are read with a byte bound, so a hostile or broken server cannot make a read buffer without limit.</summary>
public class BoundedReadTests
{
    private const int Cap = BaseService.MaxResponseBytes;

    private static ServiceConfig Config(FakeHandler api, TimeSpan? timeout = null) =>
        new() { ApiKey = "ch_key", BaseUrl = "https://coolhand.test", HttpMessageHandler = api, RequestTimeout = timeout };

    /// <summary>A body that never ends: yields <paramref name="fill"/> bytes forever and counts how many were pulled.</summary>
    private sealed class EndlessStream(byte fill) : Stream
    {
        public long Served;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, fill, offset, count);
            Served += count;
            return count;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            buffer.Span.Fill(fill);
            Served += buffer.Length;
            return new ValueTask<int>(buffer.Length);
        }
    }

    private static FakeHandler Serving(int status, EndlessStream body, string contentType = "application/json", long? declaredLength = null) => new()
    {
        Responder = (_, _) =>
        {
            var response = FakeHandler.Stream(status, body, contentType);
            if (declaredLength is { } length) response.Content.Headers.ContentLength = length;
            return response;
        },
    };

    [Fact]
    public async Task ASuccessBodyPastTheCapStopsTheDownloadAndFails()
    {
        var body = new EndlessStream((byte)' ');
        var e = await Assert.ThrowsAsync<CoolhandException>(() => new TemplateService(Config(Serving(200, body))).GetTemplateAsync("tpl_1"));
        Assert.Contains("Template request failed: response body is larger than " + Cap + " bytes", e.Message);
        Assert.InRange(body.Served, Cap, Cap + 64 * 1024); // read just past the cap, not on to the end
    }

    [Fact]
    public async Task AnOverCapContentLengthIsRefusedBeforeReading()
    {
        var body = new EndlessStream((byte)' ');
        var e = await Assert.ThrowsAsync<CoolhandException>(() =>
            new TemplateService(Config(Serving(200, body, declaredLength: Cap + 1L))).GetTemplateAsync("tpl_1"));
        Assert.Contains("response body is larger than", e.Message);
        Assert.Equal(0, body.Served);
    }

    [Fact]
    public async Task AFileDownloadPastTheCapFailsToo()
    {
        var body = new EndlessStream(0);
        var e = await Assert.ThrowsAsync<CoolhandException>(() =>
            new ClientFileService(Config(Serving(200, body, "application/octet-stream"))).DownloadClientFileAsync("file_1"));
        Assert.Contains("Client file request failed: response body is larger than", e.Message);
        Assert.InRange(body.Served, Cap, Cap + 64 * 1024);
    }

    [Fact]
    public async Task ABodyExactlyAtTheCapIsRead()
    {
        var bytes = new byte[Cap];
        var api = new FakeHandler { Responder = (_, _) => FakeHandler.Bytes(200, bytes, "application/octet-stream") };
        var file = await new ClientFileService(Config(api)).DownloadClientFileAsync("file_1");
        Assert.Equal(Cap, file.Content.Length);
    }

    [Fact]
    public async Task AnErrorBodyIsReadOnlyAtTheStart()
    {
        var body = new EndlessStream((byte)'x');
        var e = await Assert.ThrowsAsync<CoolhandHttpException>(() => new TemplateService(Config(Serving(500, body))).GetTemplateAsync("tpl_1"));
        Assert.Equal(500, e.StatusCode);
        Assert.Contains("Template request failed (500): " + new string('x', 2000), e.Message);
        Assert.DoesNotContain(new string('x', 2001), e.Message);
        Assert.InRange(body.Served, 1, BaseService.ErrorBodyReadLimit);
    }

    [Fact]
    public async Task AReplyToASubmissionPastTheCapIsLoggedAndReturnsNull()
    {
        using var logs = new LogCapture();
        var body = new EndlessStream((byte)' ');
        var service = new FeedbackService(Config(Serving(201, body)));
        Assert.Null(await service.CreateFeedbackAsync(new LlmRequestLogFeedback { Explanation = "x" }));
        Assert.Contains("response body is larger than", logs.All);
        Assert.InRange(body.Served, Cap, Cap + 64 * 1024);
    }

    [Fact]
    public async Task AnErrorReplyToASubmissionIsAlsoReadOnlyAtTheStart()
    {
        using var logs = new LogCapture();
        var body = new EndlessStream((byte)'x');
        var service = new FeedbackService(Config(Serving(500, body)));
        Assert.Null(await service.CreateFeedbackAsync(new LlmRequestLogFeedback { Explanation = "x" }));
        Assert.InRange(body.Served, 1, BaseService.ErrorBodyReadLimit);
    }

    [Fact]
    public async Task TheRequestTimeoutStillBoundsASlowBody()
    {
        var api = new FakeHandler
        {
            Responder = (_, _) => FakeHandler.Stream(200, new HangingStream(), "application/json"),
        };
        var e = await Assert.ThrowsAsync<CoolhandException>(() =>
            new TemplateService(Config(api, TimeSpan.FromMilliseconds(100))).GetTemplateAsync("tpl_1"));
        Assert.Contains("timed out", e.Message);
    }

    [Fact]
    public async Task AJsonBodyWithAByteOrderMarkStillParses()
    {
        var json = new byte[] { 0xEF, 0xBB, 0xBF }.Concat("{\"id\":\"tpl_1\"}"u8.ToArray()).ToArray();
        var api = new FakeHandler { Responder = (_, _) => FakeHandler.Bytes(200, json, "application/json") };
        var template = await new TemplateService(Config(api)).GetTemplateAsync("tpl_1");
        Assert.Equal("tpl_1", template["id"]!.GetValue<string>());
    }

    /// <summary>A body that sends nothing until it is cancelled.</summary>
    private sealed class HangingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }
}
