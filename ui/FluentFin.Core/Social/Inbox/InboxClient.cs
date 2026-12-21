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
	/// <summary>Puts a sealed pack in <paramref name="to"/>'s box; the relay's id for it.</summary>
	public async Task<InboxCall<long>> PutAsync(InboxAddress to, string sealedText, CancellationToken ct = default)
	{
		var path = InboxRequests.BoxPath(to);
		using var request = Make(HttpMethod.Put, path, null);
		request.Content = new StringContent(sealedText, System.Text.Encoding.ASCII, "text/plain");
		return await SendAsync(request, async response =>
		{
			using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
			return doc.RootElement.GetProperty("id").GetInt64();
		}, ct);
	}

	/// <summary>This PC's box after <paramref name="since"/> (a pack id; 0 for all), oldest first, at most 50.</summary>
	public async Task<InboxCall<IReadOnlyList<InboxPackRow>>> ListAsync(long since, CancellationToken ct = default)
	{
		using var request = Make(HttpMethod.Get, InboxRequests.BoxPath(me.Me), $"?since={since}");
		return await SendAsync<IReadOnlyList<InboxPackRow>>(request, async response =>
		{
			using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
			return [.. doc.RootElement.GetProperty("packs").EnumerateArray()
				.Select(p => new InboxPackRow(p.GetProperty("id").GetInt64(), p.GetProperty("body").GetString() ?? ""))];
		}, ct);
	}

	/// <summary>Deletes a pack from this PC's box once read.</summary>
	public async Task<InboxCall<bool>> DeleteAsync(long id, CancellationToken ct = default)
	{
		using var request = Make(HttpMethod.Delete, InboxRequests.PackPath(me.Me, id), null);
		return await SendAsync(request, _ => Task.FromResult(true), ct);
	}

	internal static InboxFailure FailureOf(HttpStatusCode status) => status switch
	{
		HttpStatusCode.TooManyRequests => InboxFailure.Busy,
		HttpStatusCode.Unauthorized => InboxFailure.Refused,
		HttpStatusCode.Forbidden => InboxFailure.NotLetIn,
		>= HttpStatusCode.InternalServerError => InboxFailure.Offline, // the queue is kept: only a 4xx says a pack is bad
		_ => InboxFailure.Failed,
	};

	internal HttpRequestMessage Make(HttpMethod method, string path, string? query)
	{
		var request = new HttpRequestMessage(method, new Uri(relay, path + query));
		foreach (var (name, value) in InboxRequests.Sign(me, method.Method, path, now().ToUnixTimeMilliseconds()))
		{
			request.Headers.TryAddWithoutValidation(name, value);
		}

		return request;
	}

	internal async Task<InboxCall<T>> SendAsync<T>(HttpRequestMessage request, Func<HttpResponseMessage, Task<T>> read, CancellationToken ct)
	{
		var started = Environment.TickCount64;
		try
		{
			using var response = await http.SendAsync(request, ct);
			log?.LogDebug("[inbox] {Method} answered {Status} in {Ms} ms", request.Method.Method, (int)response.StatusCode, Environment.TickCount64 - started);
			if (response.IsSuccessStatusCode)
			{
				return InboxCall<T>.Ok(await read(response));
			}

			var wait = response.Headers.RetryAfter?.Delta;
			return new InboxCall<T>(default, FailureOf(response.StatusCode), wait);
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
		{
			return new InboxCall<T>(default, InboxFailure.Offline);
		}
		catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
		{
			return new InboxCall<T>(default, InboxFailure.Failed);
		}
	}
}
