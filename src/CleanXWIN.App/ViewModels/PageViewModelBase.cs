namespace CleanXWIN.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;

/// <summary>
/// Base class for every page view model. It centralises busy state, error surfacing and safe
/// command execution so a failing operation can never crash the shell or be silently swallowed.
/// </summary>
public abstract class PageViewModelBase : ObservableObject
{
    private bool _isBusy;
    private string? _status;
    private string? _errorMessage;

    /// <summary>Stable key used for navigation and settings persistence.</summary>
    public abstract string Key { get; }

    /// <summary>Page heading shown in the shell header.</summary>
    public abstract string Title { get; }

    /// <summary>One-line description shown under the heading.</summary>
    public abstract string Subtitle { get; }

    /// <summary>Segoe MDL2 Assets glyph for the navigation entry.</summary>
    public abstract string Glyph { get; }

    /// <summary>True while a long-running operation is in progress.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        protected set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanInteract));
            }
        }
    }

    /// <summary>Inverse of <see cref="IsBusy"/>, bound to action buttons.</summary>
    public bool CanInteract => !IsBusy;

    /// <summary>Outcome text of the last operation.</summary>
    public string? Status
    {
        get => _status;
        protected set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    /// <summary>Surfaced error of the last operation, if any.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        protected set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    /// <summary>True when <see cref="Status"/> has content.</summary>
    public bool HasStatus => !string.IsNullOrWhiteSpace(Status);

    /// <summary>True when <see cref="ErrorMessage"/> has content.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    /// <summary>Called when the page becomes visible.</summary>
    public virtual Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>
    /// Runs an operation with busy/error handling. Exceptions are captured in
    /// <see cref="ErrorMessage"/> so the UI can display them; nothing is swallowed silently.
    /// </summary>
    protected async Task RunGuardedAsync(Func<Task> operation, string? successMessage = null)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        Status = null;

        try
        {
            await operation().ConfigureAwait(true);
            if (successMessage is not null)
            {
                Status = successMessage;
            }
        }
        catch (OperationCanceledException)
        {
            Status = "Operation cancelled.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
