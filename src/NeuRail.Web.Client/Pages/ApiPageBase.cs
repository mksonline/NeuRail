using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The base of every page (and dialog, such as <see cref="Components.ProjectFilesDialog"/>) that calls the NeuRail
/// API. It loads the page's data only once the page runs in the
/// browser (the server prerenders a loading state), shows a failed call as <see cref="Error"/>, marks the page
/// <see cref="Busy"/> while a call runs, sends an expired session back to the sign-in page and cancels pending calls
/// when the page goes away. Pages implement <see cref="LoadAsync"/> and wrap their own calls in <see cref="RunAsync"/>.
/// </summary>
public abstract class ApiPageBase : ComponentBase, IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();

    // How many RunAsync calls are running; calls overlap when a search starts while another is still loading.
    private int _running;

    /// <summary>The API client.</summary>
    [Inject]
    protected INeuRailApi Api { get; set; } = default!;

    /// <summary>Navigation, to send an expired session to the sign-in page.</summary>
    [Inject]
    protected NavigationManager Navigation { get; set; } = default!;

    /// <summary>The message of the last failed call, or <see langword="null"/> after a call that worked.</summary>
    protected string? Error { get; set; }

    /// <summary>
    /// The problems per field of the last form sent with <see cref="RunFormAsync"/>, keyed by the field's JSON name
    /// (such as <c>name</c>); empty when there are none.
    /// </summary>
    protected IReadOnlyDictionary<string, string[]> Problems { get; set; } = new Dictionary<string, string[]>();

    /// <summary>
    /// Whether a call is running; pages disable their buttons meanwhile so nothing is sent twice. When calls overlap it
    /// stays set until the last one ends.
    /// </summary>
    protected bool Busy => _running > 0;

    /// <summary>Cancelled when the page goes away; pass it to every API call.</summary>
    protected CancellationToken PageToken { get; }

    /// <summary>Creates the page.</summary>
    protected ApiPageBase() => PageToken = _cancellation.Token;

    /// <summary>Cancels the page's pending calls.</summary>
    public void Dispose()
    {
        // The source isn't disposed: calls still finishing may read the token after the page is gone.
        _cancellation.Cancel();
        GC.SuppressFinalize(this);
    }

    /// <summary>Loads the page's data in the browser whenever the page's parameters are set.</summary>
    /// <returns>A task that completes when the data is loaded or the load failed.</returns>
    protected override async Task OnParametersSetAsync()
    {
        if (RendererInfo.IsInteractive)
        {
            await RunAsync(LoadAsync);
        }
    }

    /// <summary>Loads the page's data. It runs only in the browser and inside <see cref="RunAsync"/>.</summary>
    /// <returns>A task that completes when the data is loaded.</returns>
    protected abstract Task LoadAsync();

    /// <summary>
    /// Runs API calls: clears <see cref="Error"/> (unless another call is still running, whose failure stays shown), sets
    /// <see cref="Busy"/> meanwhile, turns a failed call into
    /// <see cref="Error"/> (through <see cref="MessageFor"/>), and loads the sign-in page when the session expired.
    /// </summary>
    /// <param name="action">The calls to run.</param>
    /// <returns>A task that completes when the calls are done or failed.</returns>
    protected async Task RunAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_running++ == 0)
        {
            Error = null;
        }

        // Show the busy state now: when a dialog came first, the event handler has already paused once, so Blazor would
        // not render again until the calls are done, and the buttons would look enabled meanwhile.
        StateHasChanged();
        try
        {
            await action();
        }
        catch (ApiException exception) when (exception.Status == ApiException.Unauthorized)
        {
            Navigation.NavigateToSignIn();
        }
        catch (ApiException exception)
        {
            Error = MessageFor(exception);
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
        {
            // The page went away; nobody is left to show the result to.
        }
        finally
        {
            _running--;
        }
    }

    /// <summary>
    /// Sends a form like <see cref="RunAsync"/>, but when the server names the fields with problems, shows those the
    /// form shows as <see cref="Problems"/> on their fields; problems for any other field go to <see cref="Error"/>,
    /// so none is lost.
    /// </summary>
    /// <param name="action">The calls to run.</param>
    /// <param name="fields">The JSON names of the fields the form shows now.</param>
    /// <returns>A task that completes when the calls are done or failed.</returns>
    protected Task RunFormAsync(Func<Task> action, params IReadOnlyCollection<string> fields)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(fields);
        return RunAsync(async () =>
        {
            ClearProblems();
            try
            {
                await action();
            }
            catch (ApiException exception) when (exception.Errors.Count > 0)
            {
                Problems = exception.Errors.Where(problem => fields.Contains(problem.Key)).ToDictionary();
                var elsewhere = exception.Errors.Where(problem => !fields.Contains(problem.Key)).SelectMany(problem => problem.Value).ToList();
                if (elsewhere.Count > 0)
                {
                    Error = string.Join(" ", elsewhere);
                }
            }
        });
    }

    /// <summary>Whether a field has a problem.</summary>
    /// <param name="field">The field's JSON name.</param>
    /// <returns><see langword="true"/> when <see cref="Problems"/> has the field.</returns>
    protected bool HasProblem(string field) => Problems.ContainsKey(field);

    /// <summary>A field's problems as one text, for its error message.</summary>
    /// <param name="field">The field's JSON name.</param>
    /// <returns>The text, or <see langword="null"/>.</returns>
    protected string? ProblemText(string field) => Problems.TryGetValue(field, out var messages) ? string.Join(" ", messages) : null;

    /// <summary>Clears the problems, for a new start of a form.</summary>
    protected void ClearProblems() => Problems = new Dictionary<string, string[]>();

    /// <summary>The message to show for a failed call. Pages override it to explain statuses they know better.</summary>
    /// <param name="exception">The failure.</param>
    /// <returns>The message; by default the server's.</returns>
    protected virtual string MessageFor(ApiException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Message;
    }
}
