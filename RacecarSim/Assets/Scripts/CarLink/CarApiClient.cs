using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Why a call to the car's HTTP API failed.
/// </summary>
public enum CarApiFailure
{
    /// <summary>
    /// No route to the address, or the name did not resolve.
    /// </summary>
    NoRoute,

    /// <summary>
    /// The car answered but nothing listens on the port.
    /// </summary>
    Refused,

    Timeout,

    /// <summary>
    /// The car returned an error status; see StatusCode and the message.
    /// </summary>
    Http,

    /// <summary>
    /// The car is running another map command (HTTP 409).
    /// </summary>
    Busy,

    /// <summary>
    /// The reply could not be read.
    /// </summary>
    Format,

    /// <summary>
    /// A download did not match the car's SHA-256.
    /// </summary>
    Checksum,

    /// <summary>
    /// A map or file name the car would refuse.
    /// </summary>
    BadName
}

/// <summary>
/// A call to the car's HTTP API failed.
/// </summary>
public class CarApiException : Exception
{
    public CarApiFailure Failure { get; }

    /// <summary>
    /// The HTTP status for Http and Busy failures, else 0.
    /// </summary>
    public int StatusCode { get; }

    /// <summary>
    /// The car's own word for a refusal (for example "exists" or "driving"), or null.
    /// </summary>
    public string Reason { get; }

    public CarApiException(CarApiFailure failure, string message, int statusCode = 0, string reason = null) : base(message)
    {
        this.Failure = failure;
        this.StatusCode = statusCode;
        this.Reason = reason;
    }
}

/// <summary>
/// A map command for the car (POST /api/v1/action).
/// </summary>
public sealed class CarAction
{
    /// <summary>
    /// "start", "save", "stop", "load", or "recover".
    /// </summary>
    public string Action;

    public string Name;

    /// <summary>
    /// Saved map to extend (start only).
    /// </summary>
    public string From;

    public bool HasPose;
    public double PoseX;
    public double PoseY;
    public double PoseYaw;

    /// <summary>
    /// Search the whole map for the car (load only).
    /// </summary>
    public bool Global;

    /// <summary>
    /// "amcl" or "slam_toolbox" (load only); null for the car's default.
    /// </summary>
    public string Localizer;

    /// <summary>
    /// "none", "session", or "rgbd" (start only); null for the car's default.
    /// </summary>
    public string Record;
}

/// <summary>
/// Client for the car's versioned HTTP API (http://host:8084/api/v1/): car info, map service
/// state, map commands, saved maps, and file downloads with resume and checksum.
/// </summary>
/// <remarks>
/// Every call runs off the main thread and completes without capturing a context; await it from
/// the main thread to continue there.
/// </remarks>
public sealed class CarApiClient : IDisposable
{
    #region Constants
    /// <summary>
    /// Time allowed for a JSON request (in seconds).
    /// </summary>
    public const double RequestTimeout = 5;

    /// <summary>
    /// Seconds the car may take to start or stop a recording; it answers when done.
    /// </summary>
    public const double RecordingTimeout = 45;

    /// <summary>
    /// Client name sent with map commands, shown on the car as who started a run.
    /// </summary>
    public const string ClientName = "racecarsim";

    /// <summary>
    /// Longest time without data during a download (in seconds).
    /// </summary>
    public const double DefaultDownloadStall = 15;
    #endregion

    #region Public Interface
    public Uri BaseUri { get; }

    /// <summary>
    /// Time without data after which a download fails (in seconds); the partial file stays.
    /// </summary>
    public double DownloadStall { get; set; } = CarApiClient.DefaultDownloadStall;

    /// <param name="host">Car address or name, for example 10.42.0.1.</param>
    /// <param name="port">API port, 8084 by default on the car.</param>
    public CarApiClient(string host, int port)
    {
        this.BaseUri = new UriBuilder("http", host, port, "/api/v1/").Uri;
        this.http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<RacecarInfo> GetInfoAsync(CancellationToken cancellation = default)
    {
        CarLinkValue value = await this.GetJsonAsync("info", cancellation).ConfigureAwait(false);
        return CarApiClient.Parse(() => RacecarInfo.Parse(value));
    }

    public async Task<ApiState> GetStateAsync(CancellationToken cancellation = default)
    {
        CarLinkValue value = await this.GetJsonAsync("state", cancellation).ConfigureAwait(false);
        return CarApiClient.Parse(() => ApiState.Parse(value));
    }

    public async Task<List<MapEntry>> GetMapsAsync(CancellationToken cancellation = default)
    {
        CarLinkValue value = await this.GetJsonAsync("maps", cancellation).ConfigureAwait(false);
        return CarApiClient.Parse(() => MapEntry.ParseList(value));
    }

    public async Task<MapEntry> GetMapAsync(string name, CancellationToken cancellation = default)
    {
        CarApiClient.CheckName(name);
        CarLinkValue value = await this.GetJsonAsync("maps/" + name, cancellation).ConfigureAwait(false);
        return CarApiClient.Parse(() => MapEntry.Parse(value));
    }

    /// <summary>
    /// Sends a map command; returns the car's job id.
    /// </summary>
    public async Task<string> SendActionAsync(CarAction action, CancellationToken cancellation = default)
    {
        if (action.Name != null)
        {
            CarApiClient.CheckName(action.Name);
        }
        if (action.From != null)
        {
            CarApiClient.CheckName(action.From);
        }
        CarLinkValue result = await this.PostJsonAsync("action", CarApiClient.ActionBody(action), cancellation).ConfigureAwait(false);
        return ApiState.Id(result["job"]);
    }

    /// <summary>
    /// The car's finished recordings, newest first.
    /// </summary>
    public async Task<List<RecordingEntry>> GetRecordingsAsync(CancellationToken cancellation = default)
    {
        CarLinkValue value = await this.GetJsonAsync("recordings", cancellation).ConfigureAwait(false);
        return CarApiClient.Parse(() => RecordingEntry.ParseList(value));
    }

    /// <summary>
    /// Starts a recording on the car; returns its name there, with the date and time in front.
    /// </summary>
    public Task<string> StartRecordingAsync(string name = null, CancellationToken cancellation = default)
    {
        return this.SendRecordingAsync("start", name, cancellation);
    }

    /// <summary>
    /// Stops the car's recording; returns its name, or null when nothing was recording.
    /// </summary>
    public Task<string> StopRecordingAsync(CancellationToken cancellation = default)
    {
        return this.SendRecordingAsync("stop", null, cancellation);
    }

    /// <summary>
    /// Downloads one file of a saved map to a path. A partial download (path + ".part") left by
    /// an earlier attempt resumes with a range request. The file is checked against the car's
    /// SHA-256 before it replaces the path.
    /// </summary>
    /// <param name="progress">Receives the fraction done, 0 to 1, when the size is known.</param>
    public async Task DownloadFileAsync(string map, string file, string path, IProgress<double> progress = null, CancellationToken cancellation = default)
    {
        CarApiClient.CheckName(map);
        if (!CarApiClient.IsAllowedFile(map, file))
        {
            throw new CarApiException(CarApiFailure.BadName, $"'{file}' is not a map file the car serves");
        }
        await this.DownloadAsync($"maps/{map}/files/{file}", file, path, progress, cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads a recording from the car as a data package (.zip), resuming and checking it as
    /// DownloadFileAsync does.
    /// </summary>
    public async Task DownloadRecordingAsync(string recording, string path, IProgress<double> progress = null, CancellationToken cancellation = default)
    {
        if (!CarApiClient.IsValidRecordingName(recording))
        {
            throw new CarApiException(CarApiFailure.BadName, $"'{recording}' is not a valid recording name");
        }
        await this.DownloadAsync($"recordings/{recording}/package", recording, path, progress, cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// True for a map name the car accepts: letters, digits, '_' and '-', with no '-' first.
    /// </summary>
    public static bool IsValidName(string name)
    {
        return !string.IsNullOrEmpty(name) && CarApiClient.namePattern.IsMatch(name);
    }

    /// <summary>
    /// True for a recording name the car serves: as a map name, with dots after the first character.
    /// </summary>
    public static bool IsValidRecordingName(string name)
    {
        return !string.IsNullOrEmpty(name) && CarApiClient.recordingPattern.IsMatch(name);
    }

    /// <summary>
    /// True for a file the car serves for a map.
    /// </summary>
    public static bool IsAllowedFile(string map, string file)
    {
        return file == map + ".pgm" || file == map + ".yaml" || file == "meta.yaml" || file == "last_pose.yaml"
            || file == "rgbd.tar";
    }

    /// <summary>
    /// The JSON body for a map command.
    /// </summary>
    public static CarLinkValue ActionBody(CarAction action)
    {
        Dictionary<string, CarLinkValue> body = new Dictionary<string, CarLinkValue>
        {
            { "action", CarLinkValue.FromString(action.Action) },
            { "client", CarLinkValue.FromString(CarApiClient.ClientName) },
            { "confirm", CarLinkValue.FromBool(true) },
        };
        if (action.Name != null)
        {
            body["name"] = CarLinkValue.FromString(action.Name);
        }
        if (action.From != null)
        {
            body["from"] = CarLinkValue.FromString(action.From);
        }
        if (action.HasPose)
        {
            body["pose"] = CarLinkValue.FromDoubles(new[] { action.PoseX, action.PoseY, action.PoseYaw });
        }
        if (action.Global)
        {
            body["global"] = CarLinkValue.FromBool(true);
        }
        if (action.Localizer != null)
        {
            body["localizer"] = CarLinkValue.FromString(action.Localizer);
        }
        if (action.Record != null)
        {
            body["record"] = CarLinkValue.FromString(action.Record);
        }
        return CarLinkValue.FromMap(body);
    }

    public void Dispose()
    {
        this.http.Dispose();
    }
    #endregion

    private static readonly Regex namePattern = new Regex(@"^[A-Za-z0-9_][A-Za-z0-9_-]*\z");
    private static readonly Regex recordingPattern = new Regex(@"^[A-Za-z0-9_-][A-Za-z0-9._-]*\z");

    private readonly HttpClient http;

    private async Task DownloadAsync(string relative, string label, string path, IProgress<double> progress, CancellationToken cancellation)
    {
        string partial = path + ".part";
        long existing = File.Exists(partial) ? new FileInfo(partial).Length : 0;
        bool isPastEnd = false;
        using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, new Uri(this.BaseUri, relative)))
        {
            if (existing > 0)
            {
                request.Headers.Range = new RangeHeaderValue(existing, null);
            }
            await this.ExchangeAsync(request, this.DownloadStall, cancellation, async (response, limit) =>
            {
                isPastEnd = existing > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable;
                if (!isPastEnd)
                {
                    await this.ReceiveAsync(response, existing, label, partial, progress, limit).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }
        if (isPastEnd)
        {
            // The partial file is already as long as the car's file, or longer: start over.
            File.Delete(partial);
            await this.DownloadAsync(relative, label, path, progress, cancellation).ConfigureAwait(false);
            return;
        }
        if (File.Exists(path))
        {
            File.Delete(path);
        }
        File.Move(partial, path);
    }

    /// <summary>
    /// Writes a download's body to the partial file, after its existing bytes when the car resumes
    /// it, and checks the whole file against the car's SHA-256.
    /// </summary>
    private async Task ReceiveAsync(HttpResponseMessage response, long existing, string label, string partial, IProgress<double> progress, CancellationTokenSource limit)
    {
        await CarApiClient.EnsureSuccessAsync(response).ConfigureAwait(false);
        bool isResume = response.StatusCode == HttpStatusCode.PartialContent;
        if (!isResume)
        {
            existing = 0;
        }
        long? total = response.Content.Headers.ContentLength + existing;
        using (Stream source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
        using (FileStream target = new FileStream(partial, isResume ? FileMode.Append : FileMode.Create, FileAccess.Write))
        {
            byte[] buffer = new byte[81920];
            long written = existing;
            int read;
            while ((read = await source.ReadAsync(buffer, 0, buffer.Length, limit.Token).ConfigureAwait(false)) > 0)
            {
                limit.CancelAfter(TimeSpan.FromSeconds(this.DownloadStall));
                await target.WriteAsync(buffer, 0, read, limit.Token).ConfigureAwait(false);
                written += read;
                if (total.HasValue && total.Value > 0)
                {
                    progress?.Report((double)written / total.Value);
                }
            }
        }
        // A reply closed by the limit can look like one that ended
        limit.Token.ThrowIfCancellationRequested();
        limit.CancelAfter(Timeout.InfiniteTimeSpan);
        string expected = CarApiClient.Header(response, "X-Content-SHA256");
        if (expected != null)
        {
            string actual = CarApiClient.Sha256(partial);
            if (!string.Equals(expected.Trim(), actual, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(partial);
                throw new CarApiException(CarApiFailure.Checksum, $"{label} did not match the car's checksum");
            }
        }
    }

    private async Task<CarLinkValue> GetJsonAsync(string relative, CancellationToken cancellation)
    {
        using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, new Uri(this.BaseUri, relative)))
        {
            return await this.SendForJsonAsync(request, cancellation).ConfigureAwait(false);
        }
    }

    private async Task<string> SendRecordingAsync(string action, string name, CancellationToken cancellation)
    {
        Dictionary<string, CarLinkValue> body = new Dictionary<string, CarLinkValue>
        {
            { "action", CarLinkValue.FromString(action) },
            { "client", CarLinkValue.FromString(CarApiClient.ClientName) },
        };
        if (!string.IsNullOrEmpty(name))
        {
            body["name"] = CarLinkValue.FromString(name);
        }
        CarLinkValue result = await this.PostJsonAsync("recording", CarLinkValue.FromMap(body), cancellation, CarApiClient.RecordingTimeout).ConfigureAwait(false);
        return CarApiClient.Parse(() => CarLinkFields.OptionalString(result, "name"));
    }

    private async Task<CarLinkValue> PostJsonAsync(string relative, CarLinkValue body, CancellationToken cancellation, double timeout = CarApiClient.RequestTimeout)
    {
        using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, new Uri(this.BaseUri, relative)))
        {
            request.Content = new StringContent(CarLinkJson.Write(body), Encoding.UTF8, "application/json");
            return await this.SendForJsonAsync(request, cancellation, timeout).ConfigureAwait(false);
        }
    }

    private async Task<CarLinkValue> SendForJsonAsync(HttpRequestMessage request, CancellationToken cancellation, double timeout = CarApiClient.RequestTimeout)
    {
        string text = null;
        await this.ExchangeAsync(request, timeout, cancellation, async (response, limit) =>
        {
            await CarApiClient.EnsureSuccessAsync(response).ConfigureAwait(false);
            try
            {
                text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                limit.Token.ThrowIfCancellationRequested();
            }
            catch (IOException exception)
            {
                throw new CarApiException(CarApiFailure.NoRoute, $"the reply broke off: {exception.Message}");
            }
        }).ConfigureAwait(false);
        try
        {
            return CarLinkJson.Parse(text);
        }
        catch (CarLinkFormatException exception)
        {
            throw new CarApiException(CarApiFailure.Format, exception.Message);
        }
    }

    /// <summary>
    /// Sends a request and hands over the reply once its headers are here. The limit covers the
    /// whole exchange; receive may extend it.
    /// </summary>
    private async Task ExchangeAsync(HttpRequestMessage request, double seconds, CancellationToken cancellation, Func<HttpResponseMessage, CancellationTokenSource, Task> receive)
    {
        using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
        {
            limit.CancelAfter(TimeSpan.FromSeconds(seconds));
            try
            {
                using (HttpResponseMessage response = await this.http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false))
                // A read waiting for the rest of a reply ignores the token and keeps one of the few
                // connections to the car; closing the reply ends both
                using (limit.Token.Register(response.Dispose))
                {
                    await receive(response, limit).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (limit.IsCancellationRequested && !(exception is CarApiException))
            {
                cancellation.ThrowIfCancellationRequested();
                throw new CarApiException(CarApiFailure.Timeout, $"no answer from {this.BaseUri.Host}:{this.BaseUri.Port}");
            }
            catch (HttpRequestException exception)
            {
                throw CarApiClient.Classify(exception, this.BaseUri);
            }
        }
    }

    private static CarApiException Classify(Exception exception, Uri uri)
    {
        string target = $"{uri.Host}:{uri.Port}";
        for (Exception inner = exception; inner != null; inner = inner.InnerException)
        {
            if (inner is SocketException socket)
            {
                switch (socket.SocketErrorCode)
                {
                    case SocketError.ConnectionRefused:
                        return new CarApiException(CarApiFailure.Refused, $"{target} refused the connection");
                    case SocketError.TimedOut:
                        return new CarApiException(CarApiFailure.Timeout, $"no answer from {target}");
                    default:
                        return new CarApiException(CarApiFailure.NoRoute, $"cannot reach {target}: {socket.SocketErrorCode}");
                }
            }
            if (inner is WebException web && web.Status == WebExceptionStatus.NameResolutionFailure)
            {
                return new CarApiException(CarApiFailure.NoRoute, $"cannot find {uri.Host}");
            }
        }
        return new CarApiException(CarApiFailure.NoRoute, $"cannot reach {target}: {exception.Message}");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        int status = (int)response.StatusCode;
        string message = null;
        string reason = null;
        try
        {
            string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            CarLinkValue body = CarLinkJson.Parse(text);
            message = body["message"].Kind == CarLinkValueKind.String ? body["message"].AsString() : null;
            reason = body["reason"].Kind == CarLinkValueKind.String ? body["reason"].AsString() : null;
        }
        catch (CarLinkFormatException)
        {
            // Not a JSON error body; the status alone describes it
        }
        message = message ?? response.ReasonPhrase ?? "error";
        throw new CarApiException(status == 409 ? CarApiFailure.Busy : CarApiFailure.Http, $"car returned {status}: {message}", status, reason);
    }

    private static T Parse<T>(Func<T> parse)
    {
        try
        {
            return parse();
        }
        catch (CarLinkFormatException exception)
        {
            throw new CarApiException(CarApiFailure.Format, exception.Message);
        }
    }

    private static void CheckName(string name)
    {
        if (!CarApiClient.IsValidName(name))
        {
            throw new CarApiException(CarApiFailure.BadName, $"'{name}' is not a valid map name");
        }
    }

    private static string Header(HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues(name, out IEnumerable<string> values) || response.Content.Headers.TryGetValues(name, out values))
        {
            foreach (string value in values)
            {
                return value;
            }
        }
        return null;
    }

    private static string Sha256(string path)
    {
        using (SHA256 sha = SHA256.Create())
        using (FileStream stream = File.OpenRead(path))
        {
            byte[] hash = sha.ComputeHash(stream);
            StringBuilder builder = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash)
            {
                builder.Append(b.ToString("x2"));
            }
            return builder.ToString();
        }
    }
}
