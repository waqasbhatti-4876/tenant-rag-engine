using System.Net;
using System.Text;
using TenantRag.Application.Ingestion;
using TenantRag.Domain.Chunks;
using TenantRag.Infrastructure.Ingestion;

namespace TenantRag.Application.UnitTests.Ingestion;

public sealed class ParserClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sends_the_pdf_as_file_and_maps_the_elements()
    {
        // The shape of services/parser/app/models.py ParseResult.
        const string json = """
            {
              "pageCount": 2,
              "pages": [{ "page": 1, "width": 612, "height": 792 }],
              "elements": [
                { "type": "heading", "page": 1, "bbox": { "x": 72, "y": 90, "w": 300, "h": 18 }, "text": "Highlights", "level": 2 },
                { "type": "list_item", "page": 1, "bbox": { "x": 72, "y": 120, "w": 300, "h": 12 }, "text": "First point" },
                { "type": "table", "page": 2, "bbox": { "x": 50, "y": 60, "w": 500, "h": 80 }, "text": "| A |\n|---|\n| 1 |" }
              ]
            }
            """;
        var handler = new StubHandler(HttpStatusCode.OK, json, "application/pdf");

        var result = await CreateClient(handler)
            .ParseAsync(new MemoryStream("%PDF-"u8.ToArray()), "report.pdf", Ct);

        Assert.Equal("/parse", handler.Request!.RequestUri!.AbsolutePath);
        Assert.Contains("name=file", handler.Body, StringComparison.Ordinal);
        Assert.Contains("filename=report.pdf", handler.Body, StringComparison.Ordinal);

        Assert.Equal(2, result.PageCount);
        Assert.Equal(
            [ParsedElementType.Heading, ParsedElementType.ListItem, ParsedElementType.Table],
            result.Elements.Select(e => e.Type)
        );
        Assert.Equal(new BoundingBox(1, 72, 90, 300, 18), result.Elements[0].Box);
        Assert.Equal(2, result.Elements[2].Box.Page);
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity, "unreadable_pdf", "Could not read PDF")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "too_many_pages", "too many pages")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "file_too_large", "too large")]
    public async Task A_rejected_file_throws_a_rejection_with_a_readable_message(
        HttpStatusCode status,
        string code,
        string expected
    )
    {
        var problem =
            $$"""{ "title": "x", "status": {{(int)status}}, "detail": "x", "code": "{{code}}" }""";
        var client = CreateClient(new StubHandler(status, problem, "application/problem+json"));

        var error = await Assert.ThrowsAsync<DocumentRejectedException>(() =>
            client.ParseAsync(new MemoryStream(), "bad.pdf", Ct)
        );

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_error_throws_so_the_job_is_retried()
    {
        var client = CreateClient(
            new StubHandler(HttpStatusCode.ServiceUnavailable, "", "text/plain")
        );

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.ParseAsync(new MemoryStream(), "a.pdf", Ct)
        );
    }

    private static ParserClient CreateClient(StubHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://parser.test") });

    /// <summary>Answers every request with one canned response, and keeps the request to look at.</summary>
    private sealed class StubHandler(HttpStatusCode status, string body, string mediaType)
        : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Request = request;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, mediaType),
            };
        }
    }
}
