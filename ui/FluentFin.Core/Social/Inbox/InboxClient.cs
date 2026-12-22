using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace FluentFin.Core.Social.Inbox;

/// <summary>One pack in a box: the relay's id and its sealed text.</summary>
public sealed record InboxPackRow(long Id, string Body);

/// <summary>How a call to the relay ended: what came, or a plain reason and how long the relay asked to wait.</summary>
public sealed record InboxCall<T>(T? Value, InboxFailure Failure, TimeSpan? RetryAfter = null)
{
	public bool IsOk => Failure == InboxFailure.None;

	public static InboxCall<T> Ok(T value) => new(value, InboxFailure.None);
}

public enum InboxFailure
{
	None,

	/// <summary>The relay couldn't be reached (offline, DNS, timeout) or can't answer now (a 5xx, the free plan's day used up): try again later, slower.</summary>
	Offline,

	/// <summary>429: the box is full or the sender wrote too much this hour.</summary>
	Busy,

	/// <summary>401: the PC's clock is off by more than the relay allows, or the key was refused.</summary>
	Refused,

	/// <summary>403: the box's owner hasn't let this key write there (friend sync), or the box is someone else's.</summary>
	NotLetIn,

	/// <summary>Anything else (a pack it won't take, an answer Nixie can't read).</summary>
	Failed,
}

/// <summary>
/// Nixie 1.21 (friend inbox): the three calls of the relay Worker, signed with <see cref="InboxRequests"/>. Only sealed text goes out
/// and comes back; the box and the sender are keys. Off unless the user turned the inbox on (the caller decides). Logs durations
/// only, never names or boxes (design rule 10).
/// </summary>
public sealed class InboxClient(HttpClient http, Uri relay, InboxIdentity me, Func<DateTimeOffset> now, ILogger? log = null)
{
	/// <summary>The most packs read in one answer (the Worker's LIST_LIMIT): a relay that sends more is not followed.</summary>
	public const int MaxRows = 50;

	/// <summary>The most bytes read of one answer: 50 packs of 16 KB, with room.</summary>
	public const int MaxAnswer = 1024 * 1024;

	private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(30);

	private readonly Uri _relay = Checked(relay);

	/// <summary>The relay's address: https, or http on this PC only (tests).</summary>
	internal static bool IsUsable(Uri relay) => relay.Scheme == Uri.UriSchemeHttps || (relay.Scheme == Uri.UriSchemeHttp && relay.IsLoopback);

	internal static Uri Checked(Uri relay) => IsUsable(relay)
		? relay : throw new ArgumentException("the relay needs https", nameof(relay));

	/// <summary>The client to use with the relay: no redirects (a signed request goes to the relay or nowhere) and no cookies.</summary>
	public static HttpClient NewHttp() => new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = AnswerWithin };

	/// <summary>Puts a sealed pack in <paramref name="to"/>'s box; the relay's id for it.</summary>
	public async Task<InboxCall<long>> PutAsync(InboxAddress to, string sealedText, CancellationToken ct = default)
	{
		using var request = Make(HttpMethod.Put, InboxRequests.BoxPath(to), System.Text.Encoding.ASCII.GetBytes(sealedText));
		return await SendAsync(request, body =>
		{
			using var doc = JsonDocument.Parse(body);
			return doc.RootElement.GetProperty("id").GetInt64();
		}, ct);
	}

	/// <summary>This PC's box after <paramref name="since"/> (a pack id; 0 for all), oldest first, at most 50.</summary>
	public async Task<InboxCall<IReadOnlyList<InboxPackRow>>> ListAsync(long since, CancellationToken ct = default)
	{
		using var request = Make(HttpMethod.Get, $"{InboxRequests.BoxPath(me.Me)}?since={since}");
		return await SendAsync<IReadOnlyList<InboxPackRow>>(request, body =>
		{
			using var doc = JsonDocument.Parse(body);
			return [.. doc.RootElement.GetProperty("packs").EnumerateArray().Take(MaxRows)
				.Select(p => new InboxPackRow(p.GetProperty("id").GetInt64(), p.GetProperty("body").GetString() ?? ""))];
		}, ct);
	}

	/// <summary>Deletes a pack from this PC's box once read.</summary>
	public async Task<InboxCall<bool>> DeleteAsync(long id, CancellationToken ct = default)
	{
		using var request = Make(HttpMethod.Delete, InboxRequests.PackPath(me.Me, id));
		return await SendAsync(request, _ => true, ct);
	}

	internal static InboxFailure FailureOf(HttpStatusCode status) => status switch
	{
		HttpStatusCode.TooManyRequests => InboxFailure.Busy,
		HttpStatusCode.Unauthorized => InboxFailure.Refused,
		HttpStatusCode.Forbidden => InboxFailure.NotLetIn,
		>= HttpStatusCode.InternalServerError => InboxFailure.Offline, // the queue is kept: only a 4xx says a pack is bad
		_ => InboxFailure.Failed,
	};

	internal HttpRequestMessage Make(HttpMethod method, string pathAndQuery, byte[]? body = null)
	{
		var request = new HttpRequestMessage(method, new Uri(_relay, pathAndQuery));
		if (body is not null)
		{
			request.Content = new ByteArrayContent(body);
			request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
		}

		foreach (var (name, value) in InboxRequests.Sign(me, method.Method, request.RequestUri!, now().ToUnixTimeMilliseconds(), body))
		{
			request.Headers.TryAddWithoutValidation(name, value);
		}

		return request;
	}

	internal async Task<InboxCall<T>> SendAsync<T>(HttpRequestMessage request, Func<byte[], T> read, CancellationToken ct)
	{
		var started = Environment.TickCount64;
		var asked = request.RequestUri;
		using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); // HttpClient's own timeout ends at the headers
		limit.CancelAfter(AnswerWithin);
		try
		{
			using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
			log?.LogDebug("[inbox] {Method} answered {Status} in {Ms} ms", request.Method.Method, (int)response.StatusCode, Environment.TickCount64 - started);
			if (request.RequestUri != asked)
			{
				return new InboxCall<T>(default, InboxFailure.Failed); // a client that follows redirects: this answer isn't the relay's
			}

			if (response.IsSuccessStatusCode)
			{
				return await ReadAsync(response, limit.Token) is { } body ? InboxCall<T>.Ok(read(body)) : new InboxCall<T>(default, InboxFailure.Failed);
			}

			var wait = response.Headers.RetryAfter?.Delta;
			return new InboxCall<T>(default, FailureOf(response.StatusCode), wait);
		}
		catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException && !ct.IsCancellationRequested)
		{
			return new InboxCall<T>(default, InboxFailure.Offline);
		}
		catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
		{
			return new InboxCall<T>(default, InboxFailure.Failed);
		}
	}

	/// <summary>The answer's bytes, or null past <see cref="MaxAnswer"/>.</summary>
	private static async Task<byte[]?> ReadAsync(HttpResponseMessage response, CancellationToken ct)
	{
		await using var stream = await response.Content.ReadAsStreamAsync(ct);
		using var all = new MemoryStream();
		var buffer = new byte[8192];
		int n;
		while ((n = await stream.ReadAsync(buffer, ct)) > 0)
		{
			all.Write(buffer, 0, n);
			if (all.Length > MaxAnswer)
			{
				return null;
			}
		}

		return all.ToArray();
	}
}
