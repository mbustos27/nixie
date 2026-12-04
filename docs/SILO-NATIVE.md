# Silo, fully native (1.11): the seam

On a Silo server Nixie 1.11 talks only to Silo's own API (`/api/v2`), with no request to its Jellyfin-compatible
layer. A Jellyfin server goes the same way as in 1.10. This file is the map the 1.11 streams build against (S0 laid
it down; the plan is `briefs\111-plan.md`). When you change who owns a member, change this file and `SiloClient`
together: `SiloClientTests` holds them to each other.

## The pieces

- **`ServerClient`** (`ui\FluentFin.Core\Services\ServerClient.cs`) is the app's one `IJellyfinClient`, and the
  Journal's `IJournalServer`. It's registered once, in `App.xaml.cs`. `Initialize` picks a client by
  `SessionInfo.Kind`, and every call after it goes to that client unchanged:
  - `JellyfinClient` (untouched) for a Jellyfin server, and for Silo's Jellyfin layer as before;
  - `SiloClient` for a native Silo sign-in.

  Until the first sign-in, calls go to the Jellyfin client.
- **`SessionInfo.Kind`** is `ServerSessionKind.Jellyfin` or `.Silo`:
  - The sign-in sets it before `Initialize`. `JellyfinAuthenticationService.FinishSignIn` sets Jellyfin by default;
    S1's native sign-in passes `Silo`.
  - It's saved with the sign-in (`SavedUser.Kind`, as a name). An old saved sign-in has none, so it reads as Jellyfin.
    So does any name this version doesn't know.
- **`SiloClient`** (`Services\SiloClient.cs`) is `IJellyfinClient` on Silo's own API. It maps Silo's answers into the
  same Kiota models the pages read; there's no model of its own.
  - 84 of its 149 members are stubbed for good (the table below). Each returns what a non-administrator gets from Silo's
    layer today (empty, false or nothing), so the pages hide them as they do for any non-administrator.
  - One is answered on this PC ("local" in the table): `GetCultures`, the languages Settings › Playback's pickers list
    (`LocalCultures`, in the shape of Jellyfin's list). Silo's own API has no such list.
  - Every other member throws `SiloNotNativeYet`. Its `Member` names the member and its `Stream` names the stream
    that owns it.
- **`SiloIds`** (`Services\SiloIds.cs`) maps native ids to Guids and back ("Ids", below).
- **`ServerImages`** (`ui\FluentFin.Core\ServerImages.cs`) is the one place an image URL is made ("Images", below).
- **`ISiloPlayback`** (`Services\ISiloPlayback.cs`) is the protocol v3 contract S5 implements: capabilities, start,
  replan, progress (with `sequence`), stop (with `stop_id`) and stream credentials. Its DTOs serialize to the OpenAPI's
  own field names (`SiloPlaybackContractTests`).
- **The bridge's server calls:** `docs\BRIDGE.md` §7 (`server_call`, `server_result`, `connect.server.kind`). The C#
  types are in `Mpv\BridgeMessages.cs` and `BridgeCommands.cs`. S6 builds the Python forwarder and the dispatcher.

## The mpv backend on Silo (S6)

The backend holds no Silo token. Each request it needs comes to the UI as a `server_call`, and gets exactly one
`server_result` back (`docs\BRIDGE.md` §7). The Python half is `backend\jellyfin_mpv_shim\bridge_silo.py` with the
`media.py` branch (`backend\docs\bridge.md`, "Silo"). The C# half:

- **`Mpv\BridgeServerDispatcher.cs`** answers each call:
  - reads through `IJellyfinClient` (the router, so `SiloClient`'s `GetItem`, `GetSeriesEpisodes`, `GetAncestors`,
    `SetPlayed` and `SetIsFavorite`), waiting out a read's Retry-After only when it fits, and never for watched or
    favourites;
  - playback through S5's `SiloPlays` (`docs\SILO-PLAYBACK.md`), the one `SiloClient.Plays` keeps for the session.
    `get_play_info` is `PlayInfoAsync(item, SiloPlays.AskOf(body, replan))`, and a refusal is `refused` with its
    reason (`header_authenticated` for a plan that isn't signed). `session_progress` and `session_stop` are its
    `ProgressAsync` and `StopAsync`; an ended or unknown session's progress is `not_found`. So the sessions the backend
    opens are the ones the crash rule and the built-in players see, and the plan's mapping is written once;
  - the user from the session (`get_user`), and the ops with nothing to ask at once;
  - the contract's error codes, within the call's `timeoutMs`; a result that would carry a credential is `refused`.

  It's registered in `App.xaml.cs` and started at launch. A member another stream hasn't made native yet
  (`SiloNotNativeYet`) is answered `unknown_op`, and so is playback while `SiloClient.Plays` isn't wired. On a
  Jellyfin sign-in every call is `no_session`, and none comes. Answers to a backend that has since restarted are
  dropped: a new backend numbers its calls from 1 again.
- **The kind:**
  - `MpvIdentity.FromSession` connects the backend as `silo` on a native sign-in, holding no token.
  - `MpvBackendHost` refuses that connect to a backend whose `hello` doesn't list `silo`.

## Ids

**The answer: compat Guids are computed from native ids, so `SiloIds` uses the very same rule.** The library index,
the Journal, the learned skips and the saved collections are all keyed by the layer's Guids. They carry over to the
native path with no remap, and B1's `SiloIdMap` (matching TMDb and IMDb ids) isn't needed for that.

This was checked on the QA server on 2026-12-01. The native ids (8290) were turned into Guids by the rule, and the
layer's (8296) were compared: **all 42 matched**. They were 7 films, 2 series, 11 episodes, 5 seasons, 3 libraries,
6 people, 2 genres, 4 studios, 1 file (a version's media source) and the profile's user. `SiloIdsTests` keeps them
as its fixture.

Silo's id codec works like this (byte 0 of the Guid, in RFC order, is the kind):

| Kind | Byte 0 | Native id | Guid |
|---|---|---|---|
| library, file (media source), person | 1, 3, 8 | a number (`"1"`, `"5"`, `"154015672245267565"`) | bytes 8 to 15 are the number, big-endian; the rest are zero |
| item | 2 | a content id (`movie-tmdb-603`, `series-tvdb-73587`, `episode-tvdb-73587-1-2`, `local-<28 hex>`) | packed (below) |
| season | 4 | `season-tvdb-73587-1` | packed |
| genre, studio | 6, 7 | a name | a name-based UUID v5 of its UTF-8 under the kind's namespace |
| collection (a BoxSet on the layer) | 10 | an id: a number, or a ULID (the OpenAPI's examples) | a number: the numeric form; anything else: name-based |
| user | none | account id and profile id | a name-based UUID v5 of `"<account id>:<profile id>"` |

- **Packed** means: the kind, then a tag (movie `C0`, series `C1`, season `C2`, episode `C3`, local `C4`), then the
  provider (TMDb 1, IMDb 2, TheTVDB 3). Then come the id's digit count and value as unsigned LEB128 varints (IMDb's
  without `tt`), then the season and episode numbers as varints, then zeros. A local id is `C4` and its 14 hash bytes.
- Every kind follows one order, as Silo's codec does: a number first (all digits, within 64 bits: the numeric form, a
  content id like `"12345"` included), then for an item or a season the packed form, then the name-based form. So a
  collection id `"1"` is `0a000000-0000-0000-0000-000000000001`, and a ULID one is name-based.
- A content id that doesn't fit in 15 bytes, or doesn't parse, falls back to the name-based form.
- **What the QA server couldn't show** (checked on 2026-12-01 as both accounts): it has no collection (library or
  personal), no BoxSet on the layer and no `local-` title, because every file matched TMDb or TheTVDB. So these come
  from Silo's codec as its source has it, not from a live id:
  - the collection's namespace;
  - the item and season fallback namespaces;
  - the `local-` form.

  The fallback values in `SiloIdsTests` come from a second, separate implementation of the rule, not from Silo. The
  name-based mechanism itself is checked live, through the genres and studios.
- **Canonical forms.** Decoding gives Silo's canonical content id, and Silo writes every content id that way:
  - season and episode numbers with no leading zero (`strconv.Itoa`);
  - IMDb ids in lowercase, with `tt`;
  - a `local-` hash in lowercase hex;
  - a provider id's digits as they are: the digit count keeps a leading zero, so `movie-tmdb-007` stays itself.

  So every id Silo sends decodes back to itself. A hand-made form that isn't canonical (`episode-tvdb-1-01-02`,
  `TT0944947`, uppercase hex) packs to the same Guid as its canonical form and decodes to that form, exactly as
  Silo's own codec does. All of the QA server's 9 titles, 11 episodes and 5 seasons were canonical.
- The numeric and packed forms decode from the Guid alone (`SiloIds.Decode`). A name-based one can't. `SiloIds`
  keeps each name-based Guid it meets in a map, saved per server under `<data>\SiloIds\` (`Remember`, `Flush`), and
  a restart reads the map back.
- Item, library and server ids use Jellyfin's dashed form. User and media-source ids use the 32-digit form. Nixie
  parses both into a `Guid`.
- The **server id** differs between the two: the layer's comes from Silo's configuration, and the native one from
  `system/identity`. It can't be computed from the native id. S1 keeps what a saved server already has.
- `HomeCache` keys a user's files by the server's **address** and the user id. The native address (8290) isn't the
  layer's (8296). **S1's rule:** a native sign-in's files are keyed by the saved server's own address
  (`GetServerUrl()`), through `HomeCache.FilesUnder(silo address, own address)`; `IJellyfinClient.BaseUrl` stays
  Silo's own address (requests, images, the bridge). A server added at Silo's address in 1.10 has its layer's address
  as its own, and the user id is `SiloIds.ProfileUser(account, profile)`, so its saved Home, index and collections are
  found. A server added natively has Silo's address as its own, so nothing changes for it.

## Images

`ServerImages` makes every image URL:

- **On Jellyfin:** exactly the URL each call site built before, byte for byte (`ServerImagesTests` holds every shape;
  the revert check is in its notes).
- **On Silo:** the picture's signed URL as Silo gave it, through `ServerImages.Silo` (`ISiloArtwork`). Nixie never
  builds a path there and never adds a token. When no URL is known yet, it returns null, and the card shows its blur
  hash or its title.
  - Until S2 sets its own `ISiloArtwork`, none is known (`NoSiloArtwork`).
  - S2 notes each mapped URL under the Guid of the picture's owner and its kind, and S9 keeps the URLs fresh.
  - A signed URL may be absolute or root-relative. `ServerImages.Resolve` and `IsAbsolute` take either.

The 14 call sites:

| # | Where | Shape |
|---|---|---|
| 1 | `BaseItemDtoConverters.GetImage(BaseItemPerson, height)` | `ItemImage`: `fillHeight` |
| 2 | `BaseItemDtoConverters.GetImage(VirtualFolderInfo)` | `ItemImage`: no query |
| 3 | `BaseItemDtoConverters.GetImage(BaseItemDto, type, height)` (every card) | `ItemImage`: `fillHeight`, `tag` |
| 4 | `JellyfinVirtualFolderImageConverter` | `ItemImage`: no query |
| 5 to 8 | `ItemArtwork.BackdropPath`, `LogoPath`, `ThumbPath`, `PersonPath` | `ItemImagePath`: `tag`, `maxWidth` |
| 9, 10 | `HeroSlide.BackdropUri`, `LogoUri` | `ItemImage`: `fillWidth`, `tag` |
| 11 | `CinematicArtwork.StillPath` | `ItemImagePath` |
| 12 | `JournalImages.ForEntry` | `JournalPrimary`: `fillHeight`, `tag` |
| 13 | `IJellyfinClient.GetImage` (the image editor) | `JellyfinClient` as before; `SiloClient` uses `ItemImage` |
| 14 | `IJellyfinClient.GetTrickplayImage` | `JellyfinClient` as before; S5 on Silo |

The joins of a path to the address (`ItemArtworkConverters`, `CinematicArt`, `StillsAhead`) take an absolute URL as
it is.

### Signed pictures in the caches (S9)

Silo's picture URLs expire, and an expired one is a 404 (the QA server's `not_found`). WinINet keeps a picture under its
whole URL, so on Silo Nixie draws pictures from its own cache instead (`SiloArtKeeper` in Core, `SiloPictures` in the
app). On Jellyfin none of it runs.

- **The hook.** `ServerImages.Keeper` (`ISiloArtworkKeeper`) is asked in place of `ServerImages.Silo` alone, on Silo
  only. The app sets it at launch. It hears every URL the store finds, and it may answer one the store doesn't have.
- **Keys.** A picture is kept under its stable address, `SiloArtKeeper.KeyOf`:
  - the server, the path, and any query parameter that isn't the signature (`exp`, `sig`, `st`, `token`, the usual CDN
    ones);
  - so every signature of one picture finds one file, and each size (the path names it) is its own;
  - files are in `<data>\SiloArt\Pictures\`, at most 512 MB, the least recently used going first.
- **Saved pages.** Every picture handed out is noted per account in `<data>\SiloArt\Index\` (`UserFiles`: it goes when
  the user signs out). It's noted under its owner, kind, tag and width, with its **unsigned** address: no signature is
  written to disk.
  - A saved page's picture that the store doesn't know this run (Home after a restart) is answered by that address.
    It's drawn from the disk, or signed again first.
  - `HomeCache` raises `ReadingSaved` before it reads a saved page from disk, and the keeper reads its list then. So
    the saved cards find their pictures the moment they're shown.
- **Signed again, rarely.** A picture not on disk is signed again when its URL has expired (by `exp`, before it's
  asked) or the server refused it (401, 403, 404, 410):
  - first, a newer URL the store has (a page's own read brought it);
  - else its owner is read again (`GetItem`, whose answer notes the fresh URLs);
  - the store is S2's `SiloArtwork`. An item's page notes its `large` size, and the list's `medium` size stays as it
    was. So when the asked size is stale (expired, or refused this run), the keeper takes the widest size the store
    has, drawn at the asked width;
  - once per owner and expiry, 2 at a time, at most 400 an hour, and never once the account's `SiloBudget` is spent;
  - at most one read of the item per load. A read that wasn't made (the budget, the hour's most, a failure) isn't
    remembered, so a later load may ask again;
  - a picture the server refuses right after signing it again is gone: it isn't read again for that run.
  - A URL that looks expired on this PC's clock but that nothing newer replaced is still asked once: the server
    judges the expiry.
- **Off the UI thread.** A load runs on the thread pool (`Task.Run` in `GetBytesAsync`): the disk, the store and the
  server. Only the bitmap's `SetSourceAsync` is the UI's.
- **In progress.** A load that fails (refused, or cut off) is tried once more, signed again if it was refused. Then
  the bitmap stays empty, and the card's placeholder stays: its blur, its title, or `LoadingImage`'s glyph. A hero keeps
  the backdrop it showed. Bytes that don't decode are dropped from the disk.
  - `Keep` (the item pages' backdrop and logo) keeps a shown Silo bitmap for the same picture signed again only while
    it has pixels or is still coming; a failed one gives way.
- **At the close.** The app disposes the keeper after its services stop, and the keeper writes its list then (at most
  2 s), so the pictures noted in the last seconds aren't lost.
- **No token.** A picture's request carries no token, no Silo header and no cookie: the signature is its own
  permission. No log line has a URL or a signature.
- **Where pictures are made.** Every place that makes a picture from an address asks `SiloPictures.Bitmap` first:
  the card converters, `ItemArtworkConverters`, `CinematicArt`, the three heroes, the ambient backdrop, the image
  editor's `Converters.GetImage(Uri)`, and `LoadingImage.ProvideCachedResourceAsync`. `SiloPicturesTests` checks
  each one. The backdrop's colour sampler and the season stills asked ahead (`StillsAhead`, remembered by key) read
  the keeper too. The seek bar's trickplay sheets are S5's.
- **The gate.** `silo111-images-saved` (held with the rest of the set) restarts the app after every signature has
  expired, with Silo's Home and catalog answers held 20 s, so the shot is the saved Home alone. Each card in view must
  show the same picture as before, with no picture link asked. Without S9 none of the 6 had a picture.
  `silo111-images-heroes` (held, dev) reads through the dev build's hook (`HarnessPointer` kind 10, "[harness]
  pictures: ...") that Home's hero shows its backdrop faded in to opaque and a film page's hero shows its own. The
  heroes fade in on `ImageOpened`, and a Silo bitmap is filled after it's attached.

## The catalog (S2)

S2 made the catalog native: `SiloClient.Catalog.cs` (the members), `SiloCatalogMap.cs` (the mappers), `SiloPager.cs` (the pager and
the sorts) and `SiloArtwork.cs` (the pictures). The answers it was built against are the QA server's own, recorded with GETs only
(`ui\FluentFin.Core.Tests\Fixtures\SiloNative`, signatures and cursors replaced).

**The seam (S1).** The native session begins the catalog: `SiloClient.BeginCatalog(read, budget, ids)`. `read` is an authenticated
GET as the session's profile, such as `(path, ct) => sessions.GetAsync(key, path, ct)`. `ids` is
`new SiloIds(SiloIds.FolderIn(knownFolders.ApplicationData), <system/identity server id>)`. Sign-out calls `EndCatalog()`, which
saves the id map and drops the pictures. Before a session, every catalog member answers what a failure answers (null, empty), with
no request.

**What each member reads:**

| Member | Silo's read |
|---|---|
| `GetUserViews`, `GetUserViewsOrNull`, `GetUserLibraries` | `user/libraries`, kept 5 minutes (as on Jellyfin). Films are `movies`, shows are `series`, and a library of another video kind is any video; books, audiobooks, manga and podcasts are left out |
| `GetLibraryItems` | `catalog?library_id&type&sort=title&image_size=medium` through the pager: 100 a page up to a screen's ask, 200 beyond |
| `GetLibraryCounts` | the catalog's `total` (`limit=1`). Silo's lists can't count the unwatched, so that count is none |
| `GetFilters` | `catalog/filters` (genres and ratings; no years) |
| `GetItems` | a show: `catalog/series/{id}/seasons`; a season: `catalog/items/{season}/episodes` (a show's id is 404 there); a library: all of it (200 a page, at most 20,000); a collection: `catalog?source=library_collection` or `user_collection`, a box set `catalog/box-sets/{id}` |
| `GetItem`, `GetItemAsync` | `catalog/items/{id}?image_size=large` (with `library_id` when known), `catalog/people/{id}`; a library from the views; a collection as read before, else `catalog/box-sets/{id}`, `collections/{id}` or its library's `library/{id}/collections` |
| `GetAncestors` | an episode's season and show, then the library it was read in, else the one library of its kind, else the one whose catalog finds it by title (a few `q=` reads) |
| `GetSeriesEpisodes` | the seasons, then each season's episodes (specials first, as Jellyfin's Shows/Episodes) |
| `GetSeasonEpisodeFiles` | the season's episodes, then each episode's page (its versions' exact lengths, for B3's skips), at most 100 |
| `GetLocalTrailers` | the item page's `extras` of kind trailer, kept with the page |
| `GetSimilarItems` | `recommendations/similar/{id}?limit=12` |
| `Search` | `catalog?q=&type=` (films and shows together as `video`, episodes as `episode`, collections as `catalog/box-sets?q=`), in Silo's own order, gated by `catalog/search/capabilities` (search off: no matches) |
| `SearchPeople` | `catalog/people?q=` (with `media_scope=video` when Silo takes it) |
| `GetPersonItems`, `GetPersonEpisodes` | `catalog?source=person&person_id&sort=-year&type=video` (all) or `type=episode` (paged): newest first, as on Jellyfin |
| `GetSearchItems` | each item's page, at most 25 (Search Hints are none on Silo, so it's rarely asked) |

"Part of" is S4's `GetItemCollections`; S2's `SiloClient.PartOfAsync` reads it (`catalog/items/{id}/collections`) for S4 to call.

**The pager** (`SiloPager`). Silo pages by cursor only, and a cursor is signed over the whole query, `limit` included (but not
`cursor`, `seek` or `skip_total`, seen on the QA server). So one pager reads one query in fixed pages:
- each page's `next_cursor` is kept under the offset it starts at, so in-order reads follow the cursors;
- a jump sends the `window_cursor` back as `cursor=` with `seek=<offset>`. Silo has no `window_cursor` parameter (422);
- `invalid_cursor` forgets every cursor and asks the page again by `seek`, once per read;
- the total comes with the first page (`skip_total=true` after it), and reaching the end makes it exact;
- the rest of a page a range didn't use is kept for a minute for the next range;
- the window carries Silo's insertion fence, so the cursors, the window and the total are kept for 3 minutes at most
  (`SiloPager.KeptFor`), and a read from the start (a library's first page, a person's or a collection's list) drops the query's
  pagers. A title added or removed since is then right on the next read;
- a page that begins with the last page's first title again (a server that ignored the cursor) ends the read.

A list read by offset (a library's pages, a person's episodes) never leaves a card out: a kind Nixie doesn't open becomes a plain
video in its place (`SiloCatalogMap.Card`). The library page takes the cards it gets back as Silo's offsets, so a card left out
would show a title twice.

**Sorts.** Silo takes one term. Nixie's library sorts on the PC, so only the reads that ask a server order map one (`SiloSorts`): a library by name
(`title`), a person's titles newest first (`-year`, which `source=person` takes on the QA server).

| Nixie | Silo |
|---|---|
| SortName, Name, SeriesSortName | `title` |
| ProductionYear | `year` |
| PremiereDate | `release_date` |
| DateCreated | `added_at` |
| Runtime | `runtime` |
| CommunityRating | `rating_tmdb` |
| CriticRating | `rating_rt_critic` |
| DatePlayed, SeriesDatePlayed | none: the history list (`source=history`) in its own order |
| Random, PlayCount, anything else | none: the title order |

The QA server refused `rating`, `random`, `play_count` and `viewed_at` (422).

**The mapping** (`SiloCatalogMap`):
- Ids go through `SiloIds` (seasons as seasons; genres, studios and collections by name).
- This SDK's `BaseItemDto` has no `AdditionalData`. So what an item can't carry is kept on the catalog's context by the item's Guid:
  - a show's or season's `play_content_id`, for S4's Next Up (`SiloCatalogContext.PlayContentId`);
  - a card's `item_source`;
  - a collection's source and library.
- A version is a media source:
  - its id is the file's (`SiloIds`, 32 digits);
  - its path is the layer's stand-in, `/silo/{file id}.{container}`, so B3's markers read it as before.
- Streams: the video tracks are numbered from 0, then the audio tracks, then the subtitle tracks at the file index Silo names
  (else the next free one). S5 turns these indexes back into Silo's ordinals.
- `DisplayTitle` and the other members the SDK makes read-only are set through their setters, as `MovieViewModel` sets its "None".
- Trailers:
  - `videos` of kind trailer or teaser are `RemoteTrailers` (YouTube and Vimeo addresses);
  - a detail page with none says so (`[]`), so B11's TMDb lookup stays the fallback;
  - `extras` of kind trailer are local trailers.
- Silo's ThumbHashes aren't BlurHashes, so none is set.

**Pictures** (`SiloArtwork`, the `ISiloArtwork` that `BeginCatalog` puts in `ServerImages.Silo`):
- Each signed URL is noted under its owner and kind. An episode's show poster and backdrop are noted under the show, where the cards
  ask for them.
- The tag is a hash of the URL's path with its size step left out, so the same picture at another size, or signed again, keeps it.
- `Find` answers the narrowest size at least as wide as asked.
- Lists ask `image_size=medium` and pages ask `large`.
- Nothing is built, no token is added, and no URL is logged. S9 keeps the URLs fresh.

**The budget.** Every read goes through the session (counted in `SiloBudget`):
- a 429 or 503 whose `Retry-After` is 10 s or less is waited out once (the budget holds the account's reads that long);
- a longer one fails the read, and while the account is held longer than that, every read fails at once, with no request;
- every wait stops with the caller's cancellation, and with the session's end (`EndCatalog`);
- once the hour's reads are spent, the reads a page can do without (counts, similar titles, people search, the ancestors' title
  search, "Part of") aren't asked. Pages come first.

**Update Nixie.** A 410 or 426 with the problem `client_upgrade_required` (or any 426) on any catalog read raises
`SiloUpgrade.Required` (`ui\FluentFin.Core\Services\SiloUpgrade.cs`), once a run (`SiloUpgrade.Raised`). S1's shell shows the
"update Nixie" message from it. The read itself answers what a failure answers.

## Home and user data (S4)

`SiloClient.Home.cs`, on S2's catalog session (its reads, budget, mappers and ids) and S1's requests for the writes.

- **Continue watching and Next up** are one read of the profile's `continue_watching` home section, split by `item_source`
  (12 under way, 24 up next). A section with `has_more` is paged on through `catalog?source=section&scope=home` until
  both rows are full. A series' Next up is the `play_content_id` of a fresh read of the series. Latest is a library's
  catalog by `-added_at`.
- **Remove from Continue watching** is `DELETE progress/{id}/position`, as on Jellyfin (the resume point cleared, nothing
  else); its Undo puts the position back with one `sync/progress`. Reset watch progress is the same request.
- **Home's dismissals** (`home/dismissals/{surface}/{id}`, `IHomeDismissals`) are written but **called from nowhere**:
  dismissing an episode drops every card of its show from both rows until it's watched again, and Silo can send the drop
  to a connected watch service with dropped-show sync on. They're kept for a later, explicit "Hide from Next up".
- **The Journal's watched mark** is `POST watched/{id}`, which takes no date (Silo dates it now). On a film or episode
  being watched again (watched, with a resume point), Silo records another play and clears the resume point.
- **The budget:** reads a page can do without (a series' Next up, more of the section, the Journal's read) aren't asked
  once the hour's reads are spent or while a pause holds them, as S2's. A request that's never sent (no native session, a
  title with no Silo id, a pause over 10 s) says why (`AnswerTrace.Withheld`, `LoadMessages.NotAsked`), not "the server
  didn't answer".

## The library index (S3)

The index's 14 reads and the Journal's played episodes are native (`Services\SiloClient.Index.cs`, over
`Services\SiloIndexReads.cs`). Each answers as `JellyfinClient`'s does: null on a failure, `IndexRefusedException` where the
Jellyfin read throws it (401, 403), and `IndexBusyException` with the wait from a busy page (429, 503). So the index's own code
(`IndexRead`, `IndexPages`, `TextPass`, the people pass) runs unchanged, and the Jellyfin path is untouched.

**Lists.** Every list is read by S2's pager (`SiloPager`, "The catalog (S2)" above) in fixed pages of 200, and an offset range
the index asks is served from those pages. A read from a list's start is a new read: its own pager, its count asked again, no
cursor of an older read. A range that ends at a row (what was added since) is read a page at a time, so no page after it is
asked. A whole read costs one request per 200 titles, whatever range sizes the index asks. Every request goes through the
account's budget first: once the hour's reads pass `SiloBudget.HourlyMost`, no list page is asked.

| Read | Native |
|---|---|
| `GetLibraryIndexPage` | `catalog?library_id=&type=movie\|series&sort=-added_at` |
| `GetLibraryIndexPageSavedSince` | the same list, newest added first, to the first title older than the date. With its count, it reads on to that title (at most 10,001). There's no save date or change feed, so a title changed in place waits for the day's whole read (B1's lesson) |
| `GetLibraryTitleCount`, `GetIndexCheck` | one request of one title (`limit=1`): the library's `total`; `type=video`'s total and newest added |
| `GetPlayedLatelyPage` | `progress?status=completed`, newest first, only the pages the ask reaches (a marks pass stops at its last time). An episode's show comes from its content id; a `local-` id is a film only when the index says so; the play count is the index's (at least 1: Silo keeps none) |
| `GetPlayedEpisodesPage` | the same list whole ("Unfinished series", as the Jellyfin path reads every played episode), kept 2 minutes |
| `GetPlayedEpisodeCount` | the show's history card's `watched_count` (`source=history&type=series`, 3 pages, kept 2 minutes); a finished show, its own page's episode count |
| `GetFavoritesPage` | `catalog?source=favorites&type=video&sort=title` |
| `GetUserDataByIds` | `catalog?source=history&type=series` (3 pages), then a detail read for each show it lacked |
| `GetLibraryTextPage` | the library's list (each card carries its overview) |
| `GetTextByIds` | the newest 5 pages first (the new titles), then detail reads |
| `GetLibraryPeoplePage` | none and no request: no list carries the cast |
| `GetPeopleByIds` | detail reads |
| `GetItemsByIds` | the index first (no request), the marks of now laid over (the newest finished page and the page under way, kept 2 minutes), then every title outside the index (a season too) by its own page, 12 at a time until all are read or the cap stops them, and at most 12 whose picture's address isn't known |
| `GetPlayedEpisodesAsync` (Journal) | `catalog?source=history&type=episode` (names, numbers, the show), with when each was finished from the finished items |

**Detail reads** (`catalog/items/{id}`, one title each) are the only reads by id Silo has. They're capped:
- pages first: none once the account's hour reaches `SiloBudget.HourlyMost` less 1,500 (a whole read of 300,000 titles);
- at most 600 an hour, every kind together;
- at most 100 an ask of a pass. The people keep every read that finished (the rest wait); summaries are all of an ask or
  none, checked before any read, so a title is never taken as having none;
- a page's cards, 12 at a time;
- a film's box set (B1's lookups behind a whole read) counts under the same cap.

They're used for:
- a card the index doesn't have, or whose picture's address isn't known now;
- the cast;
- a summary the newest pages didn't have;
- a show's marks the history list didn't have.

**Age limits (1.11.2).** Silo hides the titles over a profile's age limits (`max_content_rating`, `max_advisory_age`,
`require_advisory_age`) from every list and page, but an index read before a limit was added kept them. Each read of every
title keeps the limits it was read under (`LibraryIndex\Limits\`, forgotten with the index). At each sign-in, restore and
profile switch the profile's limits are read (`SiloClient.ProfileLimitsAsync`: one `GET /api/v2/profiles`); stricter
(`SiloProfileLimits.StricterThan`) drops the saved index as a sign-out would for that user alone, and every title is read
again at once. Until that check answers (3 s at most) the saved index waits, and Home's saved page shows at once
without its Made by Nixie rows (`HomeCache.SavedNixieRows`, never waited for); Home's own fill brings them from the
index. So no card of a hidden title shows, and nothing else on Home waits. An index saved before 1.11.2 counts as read under no
limit (a limited profile reads it again once). Nothing of this runs on a Jellyfin server.

**One whole read.** On a native sign-in the titles' own pages carry Silo's facts (keywords, networks, scores), collected
by `SiloIndexReads.BeginFacts`. So 1.10's second, native whole read (`SiloCatalogRead.WholeAsync`) and its read of what was
added are never made. `LibraryIndex.NativeDue` asks only Silo's recommendations, and box sets are asked behind each whole
titles read. A read of what was added lays its titles' facts over the index's.

**A pause.** One longer than `BusyWaitMost` (10 s) fails a read at once with no request, as S2's do: a page's cards are the
index's, and the index's pages wait at their own pace. A shorter one is waited out.

**Last plays.** List cards carry no last play, so a whole read lays the finished films over its titles (the finished list the
played episodes' read already read): played, when, and the play count the index had (at least 1).

**People.** They come by id, the played titles first (the latest first), then favourites, then the newest added. Whatever the
hour's cap leaves stays in `PeopleToAsk` and is asked again within the hour. Every library's people are never read as a pass.
The index says so (`IndexSnapshot.PeopleByAnchors`, saved only when set), and its people slots wait only for the played and
favourite titles' people, which come within the first hour, not for 98% of every title. An index of the layer keeps its
people: S1 opens the same index for a native sign-in, and a whole read lends them (only new titles are asked).

**Pictures.** The index keeps a picture's artwork key (its tag), never its signed address. A card whose address isn't known
now (a restart, an expired signature) is read again by its own page, under the cards' cap. S9 keeps the addresses fresh in
the disk caches.

**The session.** The index reads through the catalog's session (`BeginCatalog`, "The catalog (S2)"), maps with S2's
`SiloCatalogMap.Item` and turns Guids back into native ids with its id map: ids are opaque (the fake's library ids aren't
numbers). Tests give their own (`IndexTransport`, `IndexMap`, `IndexNativeId` in `SiloClient.Index.cs`). The reads are
kept per server, profile and session. `LibraryIndex` sets `IndexLookup` (its titles by id).

## Who owns each member

`SiloClient`'s members by owner. "stub" means stubbed for good: it never throws and is never made native. "local" means
answered on this PC, with no request and no throw. Overloads
carry their parameters. The table is read by `SiloClientTests`, so keep one row per owner, with the members in
backticks. A stream marks the members it made native by naming its row `S2 native` (the test then checks they never throw
`SiloNotNativeYet`).

| Owner | Members |
|---|---|
| S1 native | `Initialize`, `Logout`, `LeaveSession`, `GetCurrentUser`, `SaveUserConfiguration`, `Authenticate`, `ApproveQuickConnect` |
| S2 native | `GetItems`, `GetLibraryItems`, `GetSimilarItems`, `GetLocalTrailers`, `Search(string)`, `Search(string, IReadOnlyList, int)`, `SearchPeople`, `GetSearchItems`, `GetPersonItems`, `GetPersonEpisodes`, `GetItem`, `GetAncestors`, `GetSeriesEpisodes`, `GetSeasonEpisodeFiles`, `GetUserViews`, `GetUserViewsOrNull`, `GetLibraryCounts`, `GetUserLibraries`, `GetFilters`, `GetItemAsync` |
| S3 native | `GetLibraryIndexPage`, `GetLibraryPeoplePage`, `GetLibraryIndexPageSavedSince`, `GetLibraryTitleCount`, `GetPlayedLatelyPage`, `GetFavoritesPage`, `GetPlayedEpisodeCount`, `GetUserDataByIds`, `GetPeopleByIds`, `GetLibraryTextPage`, `GetTextByIds`, `GetIndexCheck`, `GetPlayedEpisodesPage`, `GetItemsByIds`, `GetPlayedEpisodesAsync` |
| S4 native | `GetContinueWatching`, `GetNextUp()`, `GetNextUp(BaseItemDto)`, `GetLatestItems`, `ResetProgress`, `SetResumePosition`, `SetIsFavorite`, `SetPlayed`, `SetUserData`, `SetPlace`, `GetItemCollections`, `GetBoxSets`, `GetUserDataAsync`, `MarkPlayedAsync` |
| S5 native | `GetMediaUrl`, `GetStreamUrl`, `GetTrickplayImage`, `Playing`, `Progress`, `Stop(PlaybackStopInfo)`, `Stop()`, `GetMediaSegments` |
| local | `GetCultures` |
| stub | `GetImage`, `EndpointInfo`, `GetMediaFolders`, `GetDirectoryContents`, `GetVirtualFolders`, `DeleteItem`, `CreateLibrary`, `DeleteLibrary`, `RenameLibrary`, `GetPlaylistItems`, `GetPlaylists`, `CreatePlaylist`, `IsOwnPlaylist`, `UpdateCapabilities`, `SearchHints`, `GetControllableSessions`, `BitrateTest`, `IdentifySeries`, `IdentifyMovie`, `ApplyRemoteResult`, `UpdateMetadata`, `GetExternalIdInfo`, `GetMetadataEditorInfo`, `GetParentalRatings`, `GetImages`, `DeleteImage`, `GetImageProviders`, `SearchImages`, `UpdateImage`, `SearchSubtitles`, `DownloadSubtitle`, `DeleteSubtitle`, `RefreshMetadata`, `GetCountries`, `CreateMediaSegment`, `DeleteMediaSegment`, `GetSystemInfo`, `GetSystemStorage`, `GetActiveSessions`, `GetActivities`, `GetAllActivities`, `GetUsers`, `GetUser`, `CreateUser`, `DeleteUser`, `UpdatePolicy`, `ChangePassword`, `ResetPassword`, `GetScheduledTasks(bool?)`, `GetScheduledTasks()`, `RunTask`, `RunScheduledTask`, `Restart`, `Shutdown`, `ScanAllLibraries`, `GetConfiguration`, `GetXbmcMetadata`, `SaveXbmcMetadata`, `GetMetadata`, `SaveMetadata`, `SaveConfiguration`, `TrySaveConfiguration`, `GetTranscodeOptions`, `SaveTranscodeOptions`, `GetAvailableInfo`, `SaveLibraryOptions`, `PlayOnSession`, `TogglePlayPause`, `Stop(string)`, `ObserveWebSocket`, `GetSyncPlayGroups`, `CreateSyncPlayGroup`, `StartSyncPlayGroup`, `JoinSyncPlayGroup`, `LeaveSyncPlayGroup`, `SignalReadyForSyncPlay`, `SignalPauseForSyncPlay`, `SignalUnpauseForSyncPlay`, `SignalSeekForSyncPlay`, `SignalNewPlaylist`, `SyncTime`, `SendMessage`, `SetRatingAsync`, `GetPlaybackHistoryAsync` |

Notes for the streams:

- **S1 (done):** the native sign-in is the session (`SiloClient.Session.cs`, `SiloSessions.Native.cs`,
  `JellyfinAuthenticationService.Silo.cs`). For the other streams: **`SiloClient.SendAsync` / `GetJsonAsync`** make every
  request of Silo's own API as the signed-in profile (Bearer, `X-Profile-Id`, `X-Profile-Token`), refreshed at about
  80% of the token's life, a `401` refreshed and replayed once; `SiloClient.SessionKey` is the profile's key.
  `SessionInfo.AccessToken` is `""` on Silo (no token outside `SiloSessions`). A refusal is `SiloException`;
  `SiloFailure.UpgradeRequired` (426, 410 `client_upgrade_required`) is worded `SiloContract.UpdateNixieSignedIn`.
  `SiloClient` gains a constructor `(SiloSessions, HomeCache, KnownFolders, ILogger?)`: add dependencies there, not in a
  second constructor (dependency injection would find two). `ApproveQuickConnect` takes Silo's own device code
  (`auth/device/approve`) or a Jellyfin-compatible app's six digits (`approve-handoff`). `Initialize` begins S2's catalog
  (`BeginCatalog`: reads through `SiloSessions.GetAsync` as the profile, the session's budget, `SiloIds` keyed by Silo's own
  server id, `SiloKept.ServerId`) at every native sign-in, a restored one and a profile switch; `Logout` and any other
  sign-in end it (`EndCatalog`).
  - **Two windows of one copy (1.11.1):** a refresh runs under a lock both windows take and reads the saved pair first
    (S1). Each window still writes the whole settings file from its own memory, so every write is a read, merge and write
    under the file's own lock (`LocalSettingsService`, `Local\Nixie.Settings.<hash>`): each saved native entry keeps the
    newer token pair of the two, by when its access token was issued (`SiloSessions.KeepNewerPairs`). Only the tokens are
    taken over; the window's profile and its other changes stay. `SiloTwoWindowsSaveTests` runs two "windows" on one file.
  - **Going back to 1.10.1:** a native saved entry has no password and no token (its session is in `Silo`), so 1.10.1's
    start passes it by and asks nothing: the server list opens, and a sign-in there works through the layer as before. A
    1.10 entry moved over at its first native start loses its layer password and token the same way. On a native session
    Nixie never contacts Silo's Jellyfin layer, not even once (the coordinator's rule), so that old layer token isn't
    ended: it stays valid on Silo, unused (signing out of it there, or removing the device in Silo, ends it). Nor does the
    native path ask `compat/connect-info` or `approve-handoff` (calls whose only use is the layer). Nixie 1.7.3 and earlier read every saved password at their start and fail on an empty one,
    so going back that far needs the entry removed. Coming back to 1.11 finds the native session as it was left.
  - **The server page (b2):** an address that answers with a page that is clearly Silo's (the whole word "Silo" in its
    `<title>`, or Silo's own asset paths) opens Silo's sign-in whatever `system/info` does. Otherwise the Silo check
    (`SiloApi.DetectAsync`) has its own 8 s and follows at most one redirect, only to the same host (http to https, never
    back); a body in `system/info`'s shape counts whatever its content type. Leaving the page ends both checks, so a late
    answer opens nothing. An address equal to a saved server's `SiloUrl` goes straight to that server with no address
    check. **1.11.1:** it first reads Silo's own id there (`system/identity`, public, 5 s). When that id names another
    server than the saved one (the `ServerId` its kept native sessions read; never the row's own `Id`, which is the layer's
    for a row added in 1.10, even at the same address), Silo's sign-in opens for a new server and says so in plain words
    (`SelectServerViewModel.AnotherServerAt`), and `BuildSiloServer` never folds it into the old row. An id that can't be
    read, or a saved server with no kept session that read one, opens the saved server as before.
- **S2:** native (see "The catalog" below). `UserViewsChanged` is S2's to raise (`SiloClient.RaiseUserViewsChanged`; S7's
  library messages call `SiloClient.ForgetViews`). The router passes on only the
  events of the client in use.
- **S5 and S7:** Silo's realtime events go on the app's one message stream (the `IObserver<IOutboundWebSocketMessage>`
  the Jellyfin socket feeds). `ObserveWebSocket` is the dashboard's, so it stays a stub. S7 is "Live updates", below;
  S5 raises `ISiloPlayback.Stopped` once a stop is taken.
- **S5's playback, wired (S10):** `docs\SILO-PLAYBACK.md` is the map. In the app:
  - One `SiloPlays` per native session (`SiloClient.BeginPlayback`, `SiloClient.PlaybackSession.cs`): its requests through the
    session (`SiloSessionTransport`), its items' content ids from the catalog's id map (a packed id reads alone).
  - The built-in players' profiles and the player selected in Settings come from `SiloClient.UseBuiltInPlayers` (App start);
    VLC counts as Flyleaf (both decode with FFmpeg).
  - `ISiloPlayback.Stopped` is raised once per session, when Silo took its stop or said it had ended it (a 404, a 410, a
    `409 installation_changed`), never for a stop that didn't get through. `SiloClient.PlaybackStopped` passes on the
    current session's; the app's `SiloLive` listens to it from the start.
  - Open plays are stopped (`SiloClient.StopPlaysAsync`, 3 s at most) at Sign out, Switch user and Switch profile, before
    the session's token goes, and at the app's close after the backend's own stop (`CloseSequence`'s `stopSiloPlays`). A
    session's end (sign-out, another sign-in) lets its plays go and stops them (`SiloClient.EndPlaybackAsync`).
- **Stubs where the layer answers more:** for a non-administrator, the layer also answers `/System/Info`,
  `/Library/VirtualFolders`, `/Items/{id}/Images` and `/Search/Hints` (the QA server, as `qa-user`).
  - Only the administrator's pages use the first three, so on Silo they stay empty.
  - Search works without hints.
  - The layer's `/Localization/Cultures` also feeds Settings › Playback's language pickers, so `GetCultures` isn't a
    stub: it's answered on this PC ("local").
- **Unused in Nixie today:** `EndpointInfo`, `BitrateTest`, `GetStreamUrl`, `GetFilters` and `GetUserLibraries`.
  They are still mapped, so the table stays whole.

## Live updates (S7)

On a native sign-in, Silo's own events socket takes the Jellyfin websocket's place. `SiloLive` (`Services\SiloLive.cs`)
runs it and `SiloEventsSocket` (`Services\SiloEventsSocket.cs`) is the connection.

**The connection:**
1. `GET /api/v2/events/capabilities`, once per sign-in. Live updates that are off, refused or missing (a 4xx) end it
   quietly: the rows then follow other apps' marks on the next visit.
2. `POST /api/v2/events/ws-ticket` as the profile, for every handshake. The ticket is single-use and lasts about 30 s.
3. `GET /api/v2/events/ws?channels=user_state,catalog`, offering the subprotocols `silo.events.v2` and
   `silo.ticket.<ticket>`. The ticket is never in the address, a log or a message. A hello that asks for a
   subscription gets one.
4. **Again:** Silo ends each connection at its lifetime (300 s on the QA server, close code 4003). That one is dialled
   again at once with a new ticket, if it lasted at least 10 s: a "lifetime" of seconds waits like any other end, so it
   can't loop. Anything else waits 1, 2, 4… up to 60 s (±20%), or what Retry-After asks if that's longer. A connection
   that stops answering is given up past its lifetime.
5. **Switch user** (`SiloSessions.LeaveAsync`) stops it too, as the Jellyfin socket stops then.
6. **The end:** a refused session (401, and its refresh) ends it. So do a sign-out, another server, user or profile,
   `SignInState.Ended`, and the app closing (`SiloLive.CloseAsync` in its close sequence).

**Who starts it:** `SiloLive` is a singleton the app makes at start. It follows the sign-in (`Reconcile`) on four signals:
`HomeCache.SigningIn` (both clients' `Initialize`), `HomeCache.Forgetting`, `SiloSessions.Changed` and
`SignInState.Changed`. It listens when `SiloClient.LiveTarget` names a native sign-in: `SessionInfo.Kind` is Silo, and
`SiloSessions` has the session of the client's key (`HomeCache.FileKey` of its address and user). On a Jellyfin
sign-in it does nothing.

**Frames into the app's messages:**
- `user_state` (`user_state.changed`) becomes `UserDataChangedMessage` for the title's Guid (`SiloIds.Compat`: a
  `season-` id is a season's, any other an item's). The series' Guid follows when the frame names one.
  - Silo's frames carry no position (checked on the QA server), so each title's state is read from
    `catalog/items/{id}`: `user_state` for the marks, and `user_data` for the position and duration.
  - Marks and favourites are read after 300 ms (a burst is read once).
  - Progress is read once the title has had none for 7 s, since a play elsewhere sends it every few seconds. With
    `playback_stopped` it is read at once.
  - Another profile's frame is dropped.
  - `home_dismissal` and `not_interested` are a quiet reload.
  - Bursts past 50 titles are a quiet reload instead of the reads (below).
- `catalog` (`catalog.item.changed`) becomes one `LibraryChangedMessage` per 2 s burst, with the titles' Guids and
  their library's. A catalog event about a library also calls S2's `SiloClient.ForgetViews`: the views are read again
  at the next ask, and the top bar is told.
- **A quiet reload** is the channel's empty message. An empty `UserDataChanged` makes Home's saved rows stale; an
  empty `LibraryChanged` also has the library index checked later. It's used for a frame that can't be read, a
  failed read, and after every reconnect, since changes made while there was no socket never come. At most one per
  channel goes out every 2 s.
- **Bursts:** at most 50 titles are taken for a read in 5 minutes, and a title counts until its read finishes. Past
  that, or once the account's hour is spent (`SiloBudget.Spent`), a quiet reload replaces the reads.
- **A frame of a kind Nixie doesn't know** is logged at debug, by its kind only, never its payload.

**Playback ended:** Silo's socket doesn't say when playback stops. S5's stop raises `ISiloPlayback.Stopped`
(`SiloPlaybackStopped`: the session and the title's content id) once Silo took the stop. `SiloLive.Watch` (or
`PlaybackStopped`) reads the title at once, as the Jellyfin socket's UserDataChanged did after a stop report. This
works even when live updates are off.

**Requests:** one capabilities read per sign-in, one ticket per handshake (about 12 an hour), and one read per changed
title. All of them go through `SiloSessions`, so they count in `SiloBudget`, are refreshed there and wait out its
holds.

**Checks:**
- `SiloLiveTests` runs against a fake of Silo's realtime API (`FakeSiloEvents`).
- `LiveSiloEventsTests` is opt-in (`NIXIE_LIVE_SILO=1`) and runs on the QA server only. It makes a favourite and a
  resume position through the API as the same profile, and sees each arrive for the title's Guid.
  `NIXIE_LIVE_SILO_LONG=1` also waits out a connection's lifetime.
