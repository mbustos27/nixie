using Jellyfin.Sdk;
using Jellyfin.Sdk.Generated.Models;

namespace FluentFin.Core.Services;

// Nixie 1.26: Start over's requests on a Jellyfin server (StartOver has the steps)
public partial class JellyfinClient : IStartOverServer
{
	public IStartOverSession? OpenStartOver() => _jellyfinApiClient is null || UserId == Guid.Empty ? null : new JellyfinStartOver(this, _jellyfinApiClient, UserId);

	private sealed class JellyfinStartOver(JellyfinClient client, JellyfinApiClient api, Guid user) : IStartOverSession
	{
		public IStartOverServer Server => client;

		public bool BringsDatesBack => true;

		// each sign-in makes its own API client, with its token
		public bool IsOpen => ReferenceEquals(client._jellyfinApiClient, api) && client.UserId == user;

		private void Check()
		{
			if (!IsOpen)
			{
				throw new OtherSignInException();
			}
		}

		public async Task<IReadOnlyList<EpisodeWatch>> EpisodesAsync(Guid item)
		{
			List<BaseItemDto> all = [];
			var seen = new HashSet<Guid>();
			while (true)
			{
				Check();
				// no limit: the server sends them all at once; one that sends fewer than it says it has is read on
				var page = await api.Items.GetAsync(x =>
				{
					var query = x.QueryParameters;
					query.UserId = user;
					query.ParentId = item;
					query.Recursive = true;
					query.IncludeItemTypes = [BaseItemKind.Episode];
					query.EnableUserData = true;
					query.EnableImages = false;
					query.StartIndex = all.Count > 0 ? all.Count : null;
				});
				if (page?.Items is not { } rows)
				{
					throw new IOException("No list of episodes");
				}

				var fresh = rows.Where(x => x.Id is { } id && seen.Add(id)).ToList();
				all.AddRange(fresh);
				if (all.Count >= (page.TotalRecordCount ?? all.Count))
				{
					break;
				}

				if (fresh.Count == 0)
				{
					throw new IOException("The list of episodes ended before its end");
				}
			}

			return [.. all.OrderBy(x => x.ParentIndexNumber ?? int.MaxValue).ThenBy(x => x.IndexNumber ?? int.MaxValue).Select(x =>
				new EpisodeWatch(x.Id!.Value, x.ParentIndexNumber, x.UserData?.Played == true, x.UserData?.PlaybackPositionTicks ?? 0, x.UserData?.PlayCount, x.UserData?.LastPlayedDate, x.UserData?.IsFavorite))];
		}

		public async Task UnmarkAsync(Guid item)
		{
			Check();
			await api.UserPlayedItems[item].DeleteAsync(x => x.QueryParameters.UserId = user);
		}

		public async Task ClearPositionAsync(Guid episode)
		{
			Check();
			await api.UserItems[episode].UserData.PostAsync(new UpdateUserItemDataDto { PlaybackPositionTicks = 0 }, x => x.QueryParameters.UserId = user);
		}

		public async Task RestoreAsync(IReadOnlyList<EpisodeWatch> back, IReadOnlyDictionary<Guid, EpisodeWatch> now)
		{
			foreach (var some in back.Chunk(StartOver.AtOnce))
			{
				Check();
				await Task.WhenAll(some.Select(x => api.UserItems[x.Id].UserData.PostAsync(
					new UpdateUserItemDataDto { Played = x.Played, PlaybackPositionTicks = x.PositionTicks, PlayCount = x.PlayCount, LastPlayedDate = x.LastPlayed }, y => y.QueryParameters.UserId = user)));
			}
		}
	}
}
