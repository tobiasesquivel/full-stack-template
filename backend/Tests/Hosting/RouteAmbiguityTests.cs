using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Tests.Support.Hosts;
using Xunit;

namespace TemplateApp.Tests.Hosting;

public sealed class RouteAmbiguityTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;

    public RouteAmbiguityTests(ApiFixture fixture) => _fixture = fixture;

    [Fact]
    public void TheMonolith_HasNoTwoRoutesThatCanServeTheSameRequest() =>
        Assert.Empty(Ambiguous(_fixture.Services));

#if (LABORATORIO)
    [Fact]
    public void TheTasksHost_HasNoTwoRoutesThatCanServeTheSameRequest() =>
        Assert.Empty(Ambiguous(_fixture.TasksServices));

#endif
    [Theory]
    [InlineData("/x/{id:guid}", "/x/{legacyId:guid:regex(^ab{{2}}$)}")]
    [InlineData("/x/{id:guid}", "/x/{prefix}-{suffix}")]
    [InlineData("/x/{id:guid}", "/X/{other:bool}")]
    [InlineData("/x/{id?}", "/x")]
    [InlineData("/x/{**rest}", "/x/{id:guid}/archive")]
    [InlineData("/x/Archive", "/x/archive")]
    public void TwoPatterns_ThatCanServeTheSameRequest_Collide(string one, string other)
    {
        Assert.True(Collide(RoutePatternFactory.Parse(one), RoutePatternFactory.Parse(other)));
        Assert.True(Collide(RoutePatternFactory.Parse(other), RoutePatternFactory.Parse(one)));
    }

    [Theory]
    [InlineData("/x/{id:guid}", "/x/mine")]
    [InlineData("/x/{id:guid}/archive", "/x/{id:guid}/restore")]
    [InlineData("/x/{id:guid}", "/y/{id:guid}")]
    [InlineData("/x/{id:guid}", "/x/{id:guid}/archive")]
    public void TwoPatterns_ThatALiteralSegmentSeparates_DoNotCollide(string one, string other)
    {
        Assert.False(Collide(RoutePatternFactory.Parse(one), RoutePatternFactory.Parse(other)));
        Assert.False(Collide(RoutePatternFactory.Parse(other), RoutePatternFactory.Parse(one)));
    }

    [Theory]
    [InlineData("", "GET")]
    [InlineData("GET", "")]
    [InlineData("GET,POST", "post")]
    public void TwoMethodLists_ThatCanServeTheSameRequest_ShareAMethod(string one, string other) =>
        Assert.True(ShareAMethod(Methods(one), Methods(other)));

    [Fact]
    public void TwoMethodLists_WithoutACommonMethod_DoNotShareOne() =>
        Assert.False(ShareAMethod(Methods("GET"), Methods("POST")));

    private static string[] Methods(string list) => list.Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static List<string> Ambiguous(IServiceProvider services)
    {
        RouteEndpoint[] endpoints = [.. services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()];
        Assert.NotEmpty(endpoints);
        List<string> ambiguous = [];
        for (int i = 0; i < endpoints.Length; i++)
        {
            for (int j = i + 1; j < endpoints.Length; j++)
            {
                RouteEndpoint one = endpoints[i];
                RouteEndpoint other = endpoints[j];
                if (one.Order == other.Order && ShareAMethod(one, other) && Collide(one.RoutePattern, other.RoutePattern))
                    ambiguous.Add($"{one.RoutePattern.RawText} ({one.DisplayName}) y {other.RoutePattern.RawText} ({other.DisplayName})");
            }
        }

        return ambiguous;
    }

    private static bool ShareAMethod(Endpoint one, Endpoint other) =>
        ShareAMethod(one.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods, other.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods);

    private static bool ShareAMethod(IReadOnlyList<string>? first, IReadOnlyList<string>? second) =>
        first is not { Count: > 0 } || second is not { Count: > 0 } || first.Intersect(second, StringComparer.OrdinalIgnoreCase).Any();

    private static bool Collide(RoutePattern one, RoutePattern other) =>
        Variants(Segments(one)).Any(a => Variants(Segments(other)).Any(b => Match(a, b)));

    private static bool Match(IReadOnlyList<Segment> one, IReadOnlyList<Segment> other)
    {
        int rest = Math.Min(CatchAll(one), CatchAll(other));
        if (rest == int.MaxValue && one.Count != other.Count)
            return false;

        int until = Math.Min(rest, Math.Min(one.Count, other.Count));
        for (int i = 0; i < until; i++)
        {
            bool same = one[i].Literal is null && other[i].Literal is null
                || one[i].Literal is { } literal && string.Equals(literal, other[i].Literal, StringComparison.OrdinalIgnoreCase);
            if (!same)
                return false;
        }

        return true;
    }

    private static int CatchAll(IReadOnlyList<Segment> segments)
    {
        for (int i = 0; i < segments.Count; i++)
        {
            if (segments[i].CatchAll)
                return i;
        }

        return int.MaxValue;
    }

    private static IEnumerable<IReadOnlyList<Segment>> Variants(IReadOnlyList<Segment> segments)
    {
        yield return segments;
        if (segments.Count > 0 && segments[^1].Optional)
            yield return [.. segments.Take(segments.Count - 1)];
    }

    private static List<Segment> Segments(RoutePattern pattern) =>
        [.. pattern.PathSegments.Select(segment => new Segment(
            segment.IsSimple && segment.Parts[0] is RoutePatternLiteralPart literal ? literal.Content : null,
            segment.IsSimple && segment.Parts[0] is RoutePatternParameterPart { IsOptional: true },
            segment.Parts.OfType<RoutePatternParameterPart>().Any(part => part.IsCatchAll)))];

    private sealed record Segment(string? Literal, bool Optional, bool CatchAll);
}
