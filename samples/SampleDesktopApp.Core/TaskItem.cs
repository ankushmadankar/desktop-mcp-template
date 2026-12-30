using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SampleDesktopApp;

/// <summary>
/// One task in the sample app's list. In a real app this is your document, drawing, order and so on.
/// <see cref="Status"/> raises <see cref="PropertyChanged"/>, so a change updates the row in place and the user's selection stays.
/// Change it only on the UI thread.
/// </summary>
public sealed class TaskItem(int id, string title, string status, DateOnly due, string notes) : INotifyPropertyChanged
{
	private string _status = status;

	public event PropertyChangedEventHandler? PropertyChanged;

	public int Id { get; } = id;

	public string Title { get; } = title;

	public string Status
	{
		get => _status;
		set
		{
			if (_status == value)
				return;

			_status = value;
			OnPropertyChanged();
		}
	}

	public DateOnly Due { get; } = due;

	public string Notes { get; } = notes;

	private void OnPropertyChanged([CallerMemberName] string? name = null) =>
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class TaskStore
{
	public ObservableCollection<TaskItem> Items { get; } =
	[
		new(1, "Write the weekly report", "Open", new DateOnly(2027, 1, 15), "Two pages, with a short summary first."),
		new(2, "Review the pull request", "Open", new DateOnly(2027, 1, 20), "Check the tests and the error handling."),
		new(3, "Book a meeting room", "Done", new DateOnly(2026, 12, 18), "Room 2, Thursday morning."),
		new(4, "Update the README", "Open", new DateOnly(2027, 2, 1), "Add the new setup steps."),
	];

	public string ProjectName { get; } = "Demo project";

	public TaskItem? Find(int id) => Items.FirstOrDefault(i => i.Id == id);
}

public static class TaskStatuses
{
	public const string Open = "Open";
	public const string Done = "Done";

	/// <summary>
	/// Returns the status in its normal spelling, or <see langword="null"/> when it is not allowed.
	/// </summary>
	public static string? Normalize(string? value) =>
		string.Equals(value, Open, StringComparison.OrdinalIgnoreCase) ? Open :
		string.Equals(value, Done, StringComparison.OrdinalIgnoreCase) ? Done : null;
}
