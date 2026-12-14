using System.Net;
using System.Net.Http.Json;
using Erp.Core.Features.Departments;
using Erp.IntegrationTests.Infrastructure;
using Erp.Manufacturing.Features.Routings;
using Erp.Manufacturing.Features.WorkCenters;
using Erp.Shared.Queries;
using Erp.Shared.Users;

namespace Erp.IntegrationTests.Manufacturing;

/// <summary>Work centres: Production and Admins add, change, retire and bring them back.</summary>
public sealed class WorkCenterTests(ErpApi api) : IClassFixture<ErpApi>
{
    private readonly HttpClient production = api.LoginAs(ErpRoles.Production);
    private readonly HttpClient admin = api.LoginAs(ErpRoles.Admin);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Task<int> ProductionDepartmentAsync() =>
        api.QueryAsync<int>("SELECT department_id FROM core.department WHERE department_code = 'URT'");

    [Fact]
    public async Task Production_adds_changes_and_lists_work_centres()
    {
        var department = await ProductionDepartmentAsync();
        var code = EngineeringData.NewCode();

        var created = await production.PostAsJsonAsync("/api/work-centers", new WorkCenterRequest(code, "Lathe", department, 16, 600), Cancel);
        var workCenter = await created.ReadAsync<WorkCenterDetails>();
        var changed = await (await production.PutAsJsonAsync($"/api/work-centers/{workCenter.WorkCenterId}", new WorkCenterRequest(code, "CNC lathe", department, 24, null), Cancel))
            .ReadAsync<WorkCenterDetails>();
        var list = await production.GetFromJsonAsync<Paged<WorkCenterDetails>>($"/api/work-centers?departmentId={department}&pageSize=200", Cancel);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"/api/work-centers/{workCenter.WorkCenterId}", created.Headers.Location?.AbsolutePath);
        Assert.Equal(("URT", 16m, (decimal?)600m, true), (workCenter.DepartmentCode, workCenter.CapacityHoursPerDay, workCenter.HourlyRate, workCenter.IsActive));
        Assert.Equal(("CNC lathe", 24m, (decimal?)null), (changed.WorkCenterName, changed.CapacityHoursPerDay, changed.HourlyRate));
        Assert.Contains(list!.Items, row => row.WorkCenterId == workCenter.WorkCenterId);
        Assert.Contains(list.Items, row => row.WorkCenterCode == "WC-KESIM"); // sample data
    }

    [Fact]
    public async Task Codes_are_unique_and_capacity_is_at_most_a_day()
    {
        var department = await ProductionDepartmentAsync();
        var first = await production.NewWorkCenterAsync(department);

        var duplicate = await production.PostAsJsonAsync("/api/work-centers", new WorkCenterRequest(first.WorkCenterCode, "Second", department, 8, null), Cancel);
        var overtime = await production.PostAsJsonAsync("/api/work-centers", new WorkCenterRequest(EngineeringData.NewCode(), "Overtime", department, 25, null), Cancel);
        var idle = await production.PostAsJsonAsync("/api/work-centers", new WorkCenterRequest(EngineeringData.NewCode(), "Idle", department, 0, null), Cancel);

        await duplicate.AssertProblemAsync(HttpStatusCode.Conflict, "work_center_code_taken");
        await overtime.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request");
        await idle.AssertProblemAsync(HttpStatusCode.BadRequest, "invalid_request");
    }

    [Fact]
    public async Task The_department_must_exist_and_be_active()
    {
        var closed = await (await admin.PostAsJsonAsync("/api/departments", new DepartmentRequest($"D{Random.Shared.Next(10_000_000):D7}", "Closed shop", null, null, null), Cancel))
            .ReadAsync<DepartmentDetails>();
        await (await admin.PostAsync($"/api/departments/{closed.DepartmentId}/deactivate", null, Cancel)).ReadAsync<DepartmentDetails>();

        var unknown = await production.PostAsJsonAsync("/api/work-centers", new WorkCenterRequest(EngineeringData.NewCode(), "Nowhere", 999_999, 8, null), Cancel);
        var inactive = await production.PostAsJsonAsync("/api/work-centers", new WorkCenterRequest(EngineeringData.NewCode(), "Closed", closed.DepartmentId, 8, null), Cancel);

        await unknown.AssertProblemAsync(HttpStatusCode.BadRequest, "unknown_department");
        await inactive.AssertProblemAsync(HttpStatusCode.Conflict, "department_inactive");
    }

    [Fact]
    public async Task A_work_centre_a_draft_or_approved_routing_uses_cannot_be_retired()
    {
        var department = await ProductionDepartmentAsync();
        var bench = await production.NewWorkCenterAsync(department);
        var press = await production.NewWorkCenterAsync(department);
        var draft = await production.RoutingAsync((await admin.NewItemAsync()).ItemId, [bench.WorkCenterId]);
        var approved = await production.RoutingAsync((await admin.NewItemAsync()).ItemId, [press.WorkCenterId], approve: true);

        var benchInUse = await Deactivate(bench.WorkCenterId);
        var pressInUse = await Deactivate(press.WorkCenterId);
        Assert.Equal(HttpStatusCode.NoContent, (await production.DeleteAsync($"/api/routings/{draft.RoutingId}", Cancel)).StatusCode);
        await (await production.MakeRoutingObsoleteAsync(approved.RoutingId)).ReadAsync<RoutingDetails>();
        var benchRetired = await (await Deactivate(bench.WorkCenterId)).ReadAsync<WorkCenterDetails>();
        var pressRetired = await (await Deactivate(press.WorkCenterId)).ReadAsync<WorkCenterDetails>();

        await benchInUse.AssertProblemAsync(HttpStatusCode.Conflict, "work_center_in_use");
        await pressInUse.AssertProblemAsync(HttpStatusCode.Conflict, "work_center_in_use");
        Assert.False(benchRetired.IsActive);
        Assert.False(pressRetired.IsActive);
        await api.AssertConsistentAsync();
    }

    [Fact]
    public async Task New_operations_cannot_use_a_retired_work_centre_until_it_is_back()
    {
        var bench = await production.NewWorkCenterAsync(await ProductionDepartmentAsync());
        var routing = await production.NewRoutingAsync((await admin.NewItemAsync()).ItemId);
        await (await Deactivate(bench.WorkCenterId)).ReadAsync<WorkCenterDetails>();

        var whileRetired = await production.AddOperationAsync(routing.RoutingId, bench.WorkCenterId);
        var back = await (await production.PostAsync($"/api/work-centers/{bench.WorkCenterId}/activate", null, Cancel)).ReadAsync<WorkCenterDetails>();
        var afterwards = await production.AddOperationAsync(routing.RoutingId, bench.WorkCenterId);

        await whileRetired.AssertProblemAsync(HttpStatusCode.Conflict, "work_center_inactive");
        Assert.True(back.IsActive);
        Assert.Equal(HttpStatusCode.Created, afterwards.StatusCode);
        await api.AssertConsistentAsync();
    }

    [Theory]
    [InlineData(ErpRoles.Sales)]
    [InlineData(ErpRoles.Purchasing)]
    public async Task Only_production_and_admins_manage_work_centres(string role)
    {
        var client = api.LoginAs(role);

        var write = await client.PostAsJsonAsync("/api/work-centers", new WorkCenterRequest(EngineeringData.NewCode(), "Bench", await ProductionDepartmentAsync(), 8, null), Cancel);
        var read = await client.GetAsync("/api/work-centers", Cancel);

        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    private Task<HttpResponseMessage> Deactivate(int workCenterId) => production.PostAsync($"/api/work-centers/{workCenterId}/deactivate", null, Cancel);
}
