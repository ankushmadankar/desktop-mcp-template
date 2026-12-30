using DesktopMcp.Bridge;
using DesktopMcp.Protocol;
using SampleDesktopApp;
using SampleDesktopApp.Operations;

namespace DesktopMcp.Tests;

/// <summary>
/// The sample operations, tested without WPF: <see cref="InlineUiThread"/> stands in for the UI thread and a fake for the dialog.
/// </summary>
public class SampleOperationsTests
{
	private sealed class FakeConfirmation(bool answer) : IUserConfirmation
	{
		public int Asked { get; private set; }

		public bool Confirm(string summary, string details)
		{
			Asked++;
			return answer;
		}
	}

	/// <summary>The user says yes, but only after the AI client has stopped waiting.</summary>
	private sealed class LateYes(CancellationTokenSource client) : IUserConfirmation
	{
		public bool Confirm(string summary, string details)
		{
			client.Cancel();
			return true;
		}
	}

	private static readonly InlineUiThread _uiThread = new();

	private static Dictionary<string, string> Args(params (string Key, string Value)[] pairs) =>
		pairs.ToDictionary(p => p.Key, p => p.Value);

	[Fact]
	public async Task ListFiltersByStatus()
	{
		var response = await new ListItemsOperation(new TaskStore(), _uiThread).ExecuteAsync(Args(("status", "done")), default);

		var items = response.Data!.Value.EnumerateArray().ToList();
		Assert.Single(items);
		Assert.Equal("Done", items[0].GetProperty("status").GetString());
	}

	[Theory]
	[InlineData("abc")]
	[InlineData("-1")]
	public async Task GetRejectsAnIdThatIsNotANumber(string id)
	{
		var response = await new GetItemOperation(new TaskStore(), _uiThread).ExecuteAsync(Args(("id", id)), default);

		Assert.Equal(BridgeErrors.InvalidArgument, response.Error);
	}

	[Fact]
	public async Task GetSelectedReturnsTheSelection()
	{
		var store = new TaskStore();
		var selection = new SelectionState { Selected = store.Find(4) };

		var response = await new GetSelectedItemOperation(selection, _uiThread).ExecuteAsync(Args(), default);

		Assert.Equal(4, response.Data!.Value.GetProperty("id").GetInt32());
	}

	[Fact]
	public async Task SetStatusChangesTheItemOnYes()
	{
		var store = new TaskStore();
		var confirmation = new FakeConfirmation(true);

		var response = await new SetItemStatusOperation(store, _uiThread, new ChangeApproval(confirmation)).ExecuteAsync(Args(("id", "2"), ("status", "done")), default);

		Assert.True(response.Ok);
		Assert.Equal("Done", store.Find(2)!.Status);
		Assert.Equal(1, confirmation.Asked);
	}

	[Fact]
	public async Task SetStatusChangesNothingOnNo()
	{
		var store = new TaskStore();

		var response = await new SetItemStatusOperation(store, _uiThread, new ChangeApproval(new FakeConfirmation(false))).ExecuteAsync(Args(("id", "2"), ("status", "Done")), default);

		Assert.Equal(BridgeErrors.Denied, response.Error);
		Assert.Equal("Open", store.Find(2)!.Status);
	}

	[Fact]
	public async Task SetStatusDoesNotAskWhenNothingChanges()
	{
		var confirmation = new FakeConfirmation(false);

		var response = await new SetItemStatusOperation(new TaskStore(), _uiThread, new ChangeApproval(confirmation)).ExecuteAsync(Args(("id", "3"), ("status", "Done")), default);

		Assert.True(response.Ok);
		Assert.Equal(0, confirmation.Asked);
	}

	[Theory]
	[InlineData("2", "Deleted")]
	[InlineData("x", "Done")]
	public async Task SetStatusRejectsBadArgumentsWithoutAsking(string id, string status)
	{
		var confirmation = new FakeConfirmation(true);

		var response = await new SetItemStatusOperation(new TaskStore(), _uiThread, new ChangeApproval(confirmation)).ExecuteAsync(Args(("id", id), ("status", status)), default);

		Assert.Equal(BridgeErrors.InvalidArgument, response.Error);
		Assert.Equal(0, confirmation.Asked);
	}

	[Fact]
	public async Task SetStatusReportsAMissingItem()
	{
		var response = await new SetItemStatusOperation(new TaskStore(), _uiThread, new ChangeApproval(new FakeConfirmation(true))).ExecuteAsync(Args(("id", "99"), ("status", "Done")), default);

		Assert.Equal(BridgeErrors.NotFound, response.Error);
	}

	[Fact]
	public async Task AutoApproveChangesWithoutAskingAndReportsIt()
	{
		var store = new TaskStore();
		var confirmation = new FakeConfirmation(false);
		var approval = new ChangeApproval(confirmation) { AutoApprove = true };
		var reported = new List<string>();
		approval.AutoApproved += (_, summary) => reported.Add(summary);

		var response = await new SetItemStatusOperation(store, _uiThread, approval).ExecuteAsync(Args(("id", "2"), ("status", "Done")), default);

		Assert.True(response.Ok);
		Assert.Equal("Done", store.Find(2)!.Status);
		Assert.Equal(0, confirmation.Asked);
		Assert.Equal(["2. Review the pull request: Open → Done"], reported);
	}

	[Fact]
	public async Task YesAfterTheClientStoppedWaitingChangesNothing()
	{
		using var client = new CancellationTokenSource();
		var store = new TaskStore();
		var approval = new ChangeApproval(new LateYes(client));
		var reported = new List<string>();
		approval.ApprovedTooLate += (_, summary) => reported.Add(summary);

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			new SetItemStatusOperation(store, _uiThread, approval).ExecuteAsync(Args(("id", "2"), ("status", "Done")), client.Token));

		Assert.Equal("Open", store.Find(2)!.Status);
		Assert.Single(reported);
	}

	[Fact]
	public async Task TurningAutoApproveOffAsksAgain()
	{
		var store = new TaskStore();
		var confirmation = new FakeConfirmation(false);
		var approval = new ChangeApproval(confirmation) { AutoApprove = true };
		approval.AutoApprove = false;

		var response = await new SetItemStatusOperation(store, _uiThread, approval).ExecuteAsync(Args(("id", "2"), ("status", "Done")), default);

		Assert.Equal(BridgeErrors.Denied, response.Error);
		Assert.Equal(1, confirmation.Asked);
		Assert.Equal("Open", store.Find(2)!.Status);
	}

	[Fact]
	public async Task ForbiddenAutoApproveCannotBeTurnedOnAndStillAsks()
	{
		var store = new TaskStore();
		var confirmation = new FakeConfirmation(false);
		var approval = new ChangeApproval(confirmation, allowAutoApprove: false);

		Assert.False(approval.CanAutoApprove);
		Assert.Throws<InvalidOperationException>(() => approval.AutoApprove = true);

		var response = await new SetItemStatusOperation(store, _uiThread, approval).ExecuteAsync(Args(("id", "2"), ("status", "Done")), default);

		Assert.Equal(BridgeErrors.Denied, response.Error);
		Assert.Equal(1, confirmation.Asked);
	}
}
