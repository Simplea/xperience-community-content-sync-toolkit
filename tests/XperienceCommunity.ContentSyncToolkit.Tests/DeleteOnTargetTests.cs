using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;

using CMS.Websites;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

using XperienceCommunity.ContentSyncToolkit.Admin;
using XperienceCommunity.ContentSyncToolkit.Delete;
using XperienceCommunity.ContentSyncToolkit.Http;

namespace XperienceCommunity.ContentSyncToolkit.Tests;

// Delete on target: the parts that don't need a database. The plan, the permissions and the deleting
// were checked on the rigs (docs/specs/delete-on-target.md, Checked).
public class DeleteOnTargetTests
{
    [Test]
    public void DeleteFromSource_IsOffByDefault() =>
        Assert.That(new ContentSyncToolkitOptions().DeleteFromSource, Is.False);

    [Test]
    public void RecycleBin_IsNotAvailableOnTheMinimumVersion() =>
        // The toolkit builds against 30.8.0, before the recycle bin: Delete on target isn't offered there.
        Assert.That(KenticoDeleteApi.HasRecycleBin, Is.False);

    [Test]
    public void Controller_IsBehindTheSecret()
    {
        var filter = typeof(DeleteOnTargetController).GetCustomAttribute<TypeFilterAttribute>();
        Assert.That(filter?.ImplementationType, Is.EqualTo(typeof(ContentSyncTargetSecretFilter)));
        Assert.That(typeof(DeleteOnTargetController).GetCustomAttribute<RouteAttribute>()?.Template,
            Is.EqualTo("xperience-community/content-sync-toolkit/inventory/delete-on-target"));
    }

    private sealed class UnavailableDeleteService : ITargetDeleteService
    {
        public bool Called { get; private set; }

        public bool IsAvailable => false;

        public Task<IReadOnlyList<DeleteOnTargetPlanRow>> PlanAsync(DeleteOnTargetRequest request, CancellationToken cancellationToken)
        {
            Called = true;
            return Task.FromResult<IReadOnlyList<DeleteOnTargetPlanRow>>([]);
        }

        public Task<IReadOnlyList<DeleteOnTargetResultRow>> DeleteAsync(DeleteOnTargetRequest request, string sourceHost, CancellationToken cancellationToken)
        {
            Called = true;
            return Task.FromResult<IReadOnlyList<DeleteOnTargetResultRow>>([]);
        }
    }

    [Test]
    public async Task Controller_WhenUnavailable_AnswersABodiless404_AndNeverDeletes()
    {
        var service = new UnavailableDeleteService();
        var httpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton<ITargetDeleteService>(service).BuildServiceProvider(),
        };
        var controller = new DeleteOnTargetController { ControllerContext = new ControllerContext { HttpContext = httpContext } };
        var request = new DeleteOnTargetRequest("editor", [new DeleteOnTargetRow(Guid.NewGuid(), "en", IsPage: true)]);

        var capability = controller.GetCapability();
        var deleted = await controller.Delete(request, CancellationToken.None);

        Assert.That(capability.Result, Is.InstanceOf<EmptyResult>());
        Assert.That(deleted.Result, Is.InstanceOf<EmptyResult>());
        Assert.That(httpContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(service.Called, Is.False);
    }

    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return respond(request);
        }
    }

    private static ContentInventoryClient Client(FakeHttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://target.example.com") });

    [Test]
    public async Task Client_Capability_IsYesOnlyWhenTheTargetSaysSo()
    {
        var yes = Client(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new DeleteOnTargetCapabilityResponse(5, true)),
        }));
        var off = Client(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));

        Assert.That(await yes.CanDeleteOnTargetAsync(CancellationToken.None), Is.True);
        Assert.That(await off.CanDeleteOnTargetAsync(CancellationToken.None), Is.False);
    }

    [Test]
    public async Task Client_Plan_PostsTheUserAndRows()
    {
        var guid = Guid.NewGuid();
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new DeleteOnTargetPlanResponse(5,
                [new DeleteOnTargetPlanRow(guid, "en", true, null, "Spike", "/Spike", "spike", true, 0, null, [])])),
        });

        var rows = await Client(handler).PlanDeleteOnTargetAsync(
            new DeleteOnTargetRequest("editor", [new DeleteOnTargetRow(guid, "en", IsPage: true)]), CancellationToken.None);

        Assert.That(handler.LastRequest!.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(handler.LastRequest.RequestUri!.AbsolutePath, Is.EqualTo("/xperience-community/content-sync-toolkit/inventory/delete-on-target/plan"));
        using var body = JsonDocument.Parse(handler.LastBody!);
        Assert.That(body.RootElement.GetProperty("userName").GetString(), Is.EqualTo("editor"));
        Assert.That(body.RootElement.GetProperty("rows")[0].GetProperty("guid").GetGuid(), Is.EqualTo(guid));
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows![0].CanDelete, Is.True);
    }

    [Test]
    public async Task Client_Delete_WithoutAnAnswer_IsNull()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var rows = await Client(handler).DeleteOnTargetAsync(
            new DeleteOnTargetRequest("editor", [new DeleteOnTargetRow(Guid.NewGuid(), "en", IsPage: false)]), CancellationToken.None);

        Assert.That(handler.LastRequest!.RequestUri!.AbsolutePath, Is.EqualTo("/xperience-community/content-sync-toolkit/inventory/delete-on-target/delete"));
        Assert.That(rows, Is.Null);
    }

    private static WebPageAclConfigurationDescriptor Acl(int roleId, params string[] permissions)
    {
        var configuration = new WebPageAclConfiguration();
        configuration.Roles.Add(new WebPageAclRole { RoleID = roleId, Permissions = [.. permissions] });
        return new WebPageAclConfigurationDescriptor { PermissionsConfiguration = configuration };
    }

    [Test]
    public void PagePermission_NeedsDeleteAndReadThroughOneOfTheRoles()
    {
        var check = ContentSyncRolePermissions.PagePermissionCheck([7, 9], WebPageAclPermissions.DELETE);

        Assert.That(check(Acl(9, WebPageAclPermissions.READ, WebPageAclPermissions.DELETE)), Is.True);
        Assert.That(check(Acl(9, WebPageAclPermissions.DELETE)), Is.False, "Delete without Read has no effect");
        Assert.That(check(Acl(3, WebPageAclPermissions.READ, WebPageAclPermissions.DELETE)), Is.False, "another role");
    }
}
