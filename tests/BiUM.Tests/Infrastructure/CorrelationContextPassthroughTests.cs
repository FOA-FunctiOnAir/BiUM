using BiUM.Contract.Models;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Middlewares;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace BiUM.Tests.Infrastructure;

public sealed class CorrelationContextPassthroughTests
{
    private const string IncomingHeader = "incoming-header";

    [Fact]
    public void TryGetHeader_Returns_Incoming_Header_When_Context_Unchanged()
    {
        var incoming = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());
        var httpContext = CreateHttpContext(incoming);

        var found = CorrelationContextPassthrough.TryGetHeader(httpContext, incoming, out var header);

        found.Should().BeTrue();
        header.Should().Be(IncomingHeader);
    }

    [Fact]
    public void TryGetHeader_Ignores_Incoming_Header_When_Session_Added()
    {
        var incoming = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());
        var httpContext = CreateHttpContext(incoming);
        var current = incoming.WithCompensationSessionId(Guid.NewGuid());

        var found = CorrelationContextPassthrough.TryGetHeader(httpContext, current, out var header);

        found.Should().BeFalse();
        header.Should().BeNull();
    }

    [Fact]
    public void TryGetHeader_Ignores_Incoming_Header_When_Context_Object_Missing()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Items[CorrelationContextHttpItems.PassthroughHeader] = IncomingHeader;
        var current = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());

        var found = CorrelationContextPassthrough.TryGetHeader(httpContext, current, out _);

        found.Should().BeFalse();
    }

    [Fact]
    public void TryGetHeader_Returns_Incoming_Header_When_Accessor_Empty()
    {
        var incoming = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());
        var httpContext = CreateHttpContext(incoming);

        var found = CorrelationContextPassthrough.TryGetHeader(httpContext, null, out var header);

        found.Should().BeTrue();
        header.Should().Be(IncomingHeader);
    }

    [Fact]
    public void TryGetHeader_Returns_False_Without_Incoming_Header()
    {
        var current = CorrelationTestHelper.CreateBpmnLike(Guid.NewGuid(), Guid.NewGuid());

        var withoutHttpContext = CorrelationContextPassthrough.TryGetHeader(null, current, out _);
        var withoutHeader = CorrelationContextPassthrough.TryGetHeader(new DefaultHttpContext(), current, out _);

        withoutHttpContext.Should().BeFalse();
        withoutHeader.Should().BeFalse();
    }

    private static DefaultHttpContext CreateHttpContext(CorrelationContext incoming)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Items[CorrelationContextHttpItems.PassthroughHeader] = IncomingHeader;
        httpContext.Items[CorrelationContextHttpItems.PassthroughContext] = incoming;

        return httpContext;
    }
}