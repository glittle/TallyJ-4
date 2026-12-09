using System.IO.Pipelines;
using Backend;
using Backend.DTOs.Security;
using Backend.Middleware;
using Backend.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Backend.Tests.UnitTests;

public class AuditMiddlewareTests
{
    [Fact]
    public async Task Invoke_WritesOperationalAuditAfterTheResponseCompletes()
    {
        var audit = new Mock<ISecurityAuditService>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        audit.Setup(service => service.LogSecurityEventAsync(It.IsAny<CreateSecurityAuditLogDto>()))
            .Returns(async () =>
            {
                started.TrySetResult();
                await release.Task;
            });

        var middleware = new AuditMiddleware(
            context =>
            {
                context.Response.StatusCode = StatusCodes.Status201Created;
                return Task.CompletedTask;
            },
            NullLogger<AuditMiddleware>.Instance);
        var context = CreateContext(HttpMethods.Post);

        await middleware.InvokeAsync(context, ScopeFactory(audit.Object));

        Assert.False(started.Task.IsCompleted);
        var completing = context.Response.CompleteAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        release.TrySetResult();
        await completing;

        audit.Verify(service => service.LogSecurityEventAsync(It.Is<CreateSecurityAuditLogDto>(dto =>
            dto.EventType == SecurityEventType.OperationalActivity
            && dto.Details == "POST /api/Ballots/createBallot")), Times.Once);
    }

    [Fact]
    public async Task Invoke_LogsAuditFailure_WithoutFailingTheCompletedResponse()
    {
        var audit = new Mock<ISecurityAuditService>();
        audit.Setup(service => service.LogSecurityEventAsync(It.IsAny<CreateSecurityAuditLogDto>()))
            .ThrowsAsync(new InvalidOperationException("audit store unavailable"));

        var middleware = new AuditMiddleware(
            context =>
            {
                context.Response.StatusCode = StatusCodes.Status201Created;
                return Task.CompletedTask;
            },
            NullLogger<AuditMiddleware>.Instance);
        var context = CreateContext(HttpMethods.Post);

        await middleware.InvokeAsync(context, ScopeFactory(audit.Object));
        await context.Response.CompleteAsync();

        Assert.Equal(StatusCodes.Status201Created, context.Response.StatusCode);
        audit.Verify(service => service.LogSecurityEventAsync(It.IsAny<CreateSecurityAuditLogDto>()), Times.Once);
    }

    [Fact]
    public async Task Invoke_SkipsGetRequests()
    {
        var audit = new Mock<ISecurityAuditService>();
        var middleware = new AuditMiddleware(
            _ => Task.CompletedTask,
            NullLogger<AuditMiddleware>.Instance);
        var context = CreateContext(HttpMethods.Get);

        await middleware.InvokeAsync(context, ScopeFactory(audit.Object));
        await context.Response.CompleteAsync();

        audit.Verify(service => service.LogSecurityEventAsync(It.IsAny<CreateSecurityAuditLogDto>()), Times.Never);
    }

    private static DefaultHttpContext CreateContext(string method)
    {
        var context = new DefaultHttpContext();
        var response = new CompletingResponseFeature();
        context.Features.Set<IHttpResponseFeature>(response);
        context.Features.Set<IHttpResponseBodyFeature>(response);
        context.Request.Method = method;
        context.Request.Path = "/api/Ballots/createBallot";
        return context;
    }

    /// <summary>
    /// DefaultHttpContext does not run OnCompleted. The host does, when the
    /// response body completes. This feature does that same step.
    /// </summary>
    private sealed class CompletingResponseFeature : IHttpResponseFeature, IHttpResponseBodyFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> _completed = [];

        public int StatusCode { get; set; } = StatusCodes.Status200OK;
        public string? ReasonPhrase { get; set; }
        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
        public Stream Body { get; set; } = new MemoryStream();
        public Stream Stream => Body;
        public bool HasStarted { get; private set; }
        public PipeWriter Writer { get; } = PipeWriter.Create(Stream.Null);

        public void OnCompleted(Func<object, Task> callback, object state) =>
            _completed.Add((callback, state));

        public void OnStarting(Func<object, Task> callback, object state)
        {
        }

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            HasStarted = true;
            return Task.CompletedTask;
        }

        public async Task CompleteAsync()
        {
            HasStarted = true;
            foreach (var (callback, state) in _completed)
            {
                await callback(state);
            }
        }

        public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellation)
            => Task.CompletedTask;

        public void DisableBuffering()
        {
        }
    }

    private static IServiceScopeFactory ScopeFactory(ISecurityAuditService audit)
    {
        var services = new ServiceCollection();
        services.AddSingleton(audit);
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }
}
