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
  permission. No log line has a URL or a signature. 1.12.2: it says Nixie's own User-Agent, as its outside requests do
  (`Nixie/<version> (<the repository's address>)`); the gate checks the other host saw no `x-silo-*` or `x-profile-*`
  header, by prefix.
- **Unsigned pictures (1.12.1).** A Silo that doesn't proxy its pictures hands them out with no signature: an item's
  as TMDb's or TVDB's own address on their host (`https://image.tmdb.org/t/p/w300/….jpg`), a collection's
  root-relative on its own (`/images/collection-templates/…`). The QA server proxies everything through its signed
  `/api/v2/artwork/…`, so 1.11 and 1.12.0 met these only on a real server (the owner's, 2026-12-04: 413 of 415 noted
  pictures unsigned, 401 of them on TMDb's or TVDB's host; every Home card blank but the 2 signed ones). They took each for a saved page's stripped address, read its item again to
  "sign" it, got the same URL back and gave up: no picture, and one of the 400 hourly reads spent per card.
  - A URL the store handed out with no signature is asked **as it is**, never signed again, and never the cause of a
    read of its item. Refused, it takes only another URL the store has for it now; else the placeholder stays.
  - The saved list notes whether each address was signed (`"p"`: true for a public one). An entry from a list written
    before 1.12.1 can't say, so it's asked as it is first and signed again only when the server refuses it. 1.12.2: for
    such an address any 4xx is a refusal (Silo's answer to a missing signature need not be one of the four), but a 408 or
    a 429, which say nothing about the address.
  - 1.12.2: an address with no signature that was refused isn't asked again for `RefusedHold` (30 minutes; a clock set
    back past the refusal asks once more). A card drawn again in that time takes a newer address the store has, or one
    not known to be public is signed again; else the placeholder stays, with no request.
  - 1.12.2: whether an address is public is worked out again each time the load's address changes (a page's read can
    note a public one while a load runs).
  - A failed request is logged by its host and why (a status, too big, cut off, empty, or the error's kind), the
    first of each and every hundredth at Information, the rest at Debug. Never its path or query.
  - The gate's `silo111-images-outside` runs the fake with `native_art_host` `outside` (its second port as the
    picture host) and checks every card in view on Home and in Movies has its picture, in Classic and Drive-in.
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
| `GetLibraryItems` | `catalog?library_id&type&sort=title&image_size=medium` through the pager: 100 a page up to a screen's ask, 200 beyond; 1.12.3: `sort=-title`, `added_at` or `-added_at` for a library shown in that sort |
| `GetLibraryCounts` | the catalog's `total` (`limit=1`). Silo's lists can't count the unwatched, so that count is none |
| `GetFilters` | `catalog/filters` (genres and ratings; no years) |
| `GetItems` | a show: `catalog/series/{id}/seasons`; a season: `catalog/items/{season}/episodes` (a show's id is 404 there); a library: all of it (200 a page, at most 20,000); a collection: `catalog?source=library_collection` or `user_collection`, never with `library_id` (1.13.1: it filters the titles to that library, and a server collection draws from other libraries), a box set `catalog/box-sets/{id}` |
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

**Library pages in the sort shown (1.12.3).** A library shown in a sort (kept across restarts since 1.12.3) asks its pages in it where the pages then come in the library's own order: the title either way and the date added (`-title`, `added_at`, `-added_at`; every title has both). Then the first page is the first screen and a later page never lands above it. A title can lack a release date, a runtime or a rating, and where Silo puts one that does (first or last) isn't known to match the library's (first going up, last going down), so those, date played, play count and Nixie's own sorts are asked by title and sorted on the PC; the first card then takes the keyboard once every page is in. A term Silo refuses (422 `invalid_sort_field`) is asked by title for the rest of that sign-in (`SiloClient.SortsLibraryBy`). The opt-in live check `LiveSiloLibraryOrderTests` checks the order on the QA server and records where it puts the titles that lack a value.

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

- **Continue watching and Next up** (1.12.3, "Match Silo") are one read: `home/sections` listed at every read, then
  Continue watching is the profile's video `continue_watching` row (its `title_key` is `home.section.continueWatching`;
  Continue Listening and Continue Reading share the `section_type`; else the first other one whose cards are videos),
  in Silo's order: its titles under way, `in_progress` cards (a title watched again too: played, with its resume
  point). Next up is Silo's own `next_up` row when Silo lists one (the profile's Next Up mode "separate"), less a title
  Continue watching shows (Home also leaves out its show, and keeps one episode of a show).
  - **1.23.3, the "combined" mode** (Silo's default: no `next_up` row listed, the Continue Watching row holds `next_up`
    cards too): Home's Next up is that row's next episodes, in Silo's order, and Continue watching keeps the rest. A
    next episode is a card whose `item_source` is `next_up` (else one with no `position_seconds`) and that has no
    resume point; a `next_up` card that does have one is under way and stays in Continue watching, with its Remove and
    `continue_watching`'s hide. Each row has its own most (100), so a next episode takes none of Continue watching's
    places; the section is read on while Continue watching has room, five more pages at most, within the hourly
    budget. Home's Next up rule applies to the next episodes as to any Next up (not a show Continue watching has, one
    episode a show), and the log's Next up line says "not listed, its cards taken from Continue watching's row".
    This reverses 1.12.3 ("Match Silo"), which showed the row as Silo sends it, both kinds in one row as on Silo's own
    Home, and so left Next up empty for good on such a profile (Drive-in's sign said "Nothing up next").
  - **Settings.** "Include shows I'm rewatching" off leaves out what is marked watched: in Continue watching (a title
    watched again) and, 1.23.3, in Next up in both modes (a `next_up` card marked watched is the next episode of a show
    watched again; Silo's rows are not asked without them, so Home leaves them out). On, the default, they show, as on
    Silo's page. "Hide after N days" applies to Continue watching only.
  Cards Nixie doesn't show (an audiobook, a book) are left out. A row holds at most one read's cards (100);
  `has_more` is paged on through `catalog?source=section&scope=home` while cards left out leave it short. One line at
  the log's normal level per row says how its row was found, what Home shows of each kind (Settings at their defaults)
  and what was left out and why (no names, ids or addresses).
  A next episode (in Next up, in either mode) has no Remove (it has no resume point), and its hide is `next_up`'s. A series'
  Next up is the `play_content_id` of a fresh read of the series. 1.23.1: a show's Play starts there too (the same read,
  beside its seasons in `GetSeriesEpisodes`, marks that episode: `ItemPlay.ServerSays`), because a season's episode rows
  carry no dates, so which of two episodes under way was played last only Silo knows; when the read fails or names no
  episode that is not finished, the rows decide (`ItemPlay.StartIndex`). Latest is a library's catalog by `-added_at`.
- **A show being watched again** (1.25.3; Nixie TV 1.5.6's rule, `SiloRewatch`; Settings' "Include shows I'm rewatching", on by
  default): Silo's next episode, its card and `play_content_id` alike, is the next unwatched one, so a rewatch of season 4 came
  with season 10. Home's Next up and its See all, a show's Next up and its Play go on with the episode after the one finished
  last, in both Next Up modes, when it was watched before and isn't under way.
  - `progress?status=completed` (one page of 200) has the order, and `history` (one row a show, its last watch: `completed`,
    `source`) which episode was finished last: one removed from Continue watching is dated now too, and is offered, not skipped.
  - A run is that episode and the one finished before it, in order, in one season or over a season's edge, at most 30 days
    apart; one other episode dated between them is passed over, unless it is the one after the last (the last one played twice). So a rewatch is followed from its second episode. Episodes marked by hand (three or more within 2 minutes) make none;
    two episodes of one file, dated alike, count as one; specials are passed over.
  - A show with nothing unwatched is in neither row: in the separate mode it is added after Silo's, from the first episode
    watched again; in the combined mode it isn't. A show hidden from Home is in neither row too. Silo has no list of
    a profile's hides and no field on the show (only `profile/export`, the whole profile, names them), so (TV 1.5.6's rule): one with
    episodes left to watch (its `play_content_id`, read at each load) is a hidden one, whatever device hid it, and isn't added; for one
    seen to its end the hides made on this PC are kept (`HiddenShows`), and it isn't added until it is watched again after the hide (the
    note goes then), or the hide is undone. The show's own page goes on either way.
  - Silo's own answer is read first. These reads are never begun during a pause, and a 429 fails them at once. A page waits 1.5 s for
    them (`SiloClient.RewatchWait`); they go on behind it until the sign-in ends (2 minutes at most), and Home reads its rows again
    when they bring other cards (`HomeReads.Late`), never twice in a row for the same ones. Meanwhile, and where something can't be read, a show keeps the card it was last
    known by as long as Silo's own next episode is the same. Home and the show's page share what was found.
  - Home reads the finished titles, and once for each change the history and three shows' lists at most; a show's Play needs the
    first two only (it has the episodes).
  - An unwatched next episode, the show's end and an id not in the packed form leave Silo's answer.
  - Two kinds of entry in the finished list aren't dated at an end, and are left out: a watched episode with a spot (dated at the spot;
    it is under way again), and one with `duration_seconds` 0 (a short play's place Nixie kept, removed since; dated at the removal).
- **Start over** (1.26; Nixie TV 1.5.6 has the same; `StartOver`, `SiloClient.StartOver.cs`): `DELETE watched/{show or season}`, then
  `DELETE progress/{episode}/position` for a resume point Silo kept. What each episode is at is read before, every page of it, and
  the Undo goes by it: `POST watched/{id}` for each that was watched, then `sync/progress` for the resume points (100 at once, with no
  date, so Silo dates them now). Play dates and counts don't come back: Silo takes neither.
  - Silo's next episode after it is another one than the first of what started over. So Next up and the show's Play hold that first
    episode (`UpNextHold`, a file per server and profile, 20 at most) until an episode of the show is watched, or a year has passed. A
    finished hold is deleted, so a later reset can't bring it back. A special watched, or an episode taken out of Continue
    watching, doesn't end it.
  - A show held this way is placed by the time it started over: after the shows watched since. Undo puts back what Next up had, a
    rewatch's place too; that one counts only while "Include shows I'm rewatching" is on.
  - A read that failed is no answer: the held episode's last known card stays, and no hold ends while the history can't be read. When the
    lookup is late or fails, the show's Play is at the held episode if the episodes just read have nothing of its season watched; a late
    answer that differs moves it on the open page, with nothing asked again. What is finished or marked watched in Nixie ends the hold
    at once.
  - After a season was unmarked, `play_content_id` is the show's first unwatched episode even when a later one was watched since (the
    first one skipped); Silo's Home goes on after that one, and so do the show's Play and Next up (`SiloRewatch.IsBehind`).
  - What is to be put back is in a file per server and profile (`StartOver`, ids and states only) from before the reset until its Undo is
    over, on Jellyfin too. An Undo that was pressed and cut off is finished at the profile's next sign-in, within a day; one never
    pressed is dropped. The close waits up to 5 s for what is being sent.
- **A short play's place** (1.25.3; Nixie TV 1.5.6's rule, `SiloShortPlay`; facts from the QA server, 2027-01-01): Silo drops a spot
  under `playback.min_resume_threshold`, a share of the title Nixie can't read (a minute of a 22-minute episode was lost). What it held
  before stays, and the stop's answer is the same as for a kept spot.
  - After the stop, a play with 30 s watched (time playing: no jumps, no pauses; a session Silo ended and the one after it are one play)
    asks `progress?limit=50` what Silo holds. When that is nothing, or a spot from before the play or from earlier in it, the place
    goes to `sync/progress` with `duration_ms: 0` (with the length given the limit applies again), `updated_at` the play's end, and no
    `force_overwrite`: last write wins, so another device's newer spot, a removal or a watched mark stays. The answer is "success" for
    a dropped write too, so it is read back. Once more after a failure, from the read on.
  - Never in the credits, in the last tenth, or for anything but a film or an episode. A watched title stays watched.
  - The stop waits up to 2 s for it (`SiloPlays.PlaceWait`), so Home, read right after, has the place. One kept later is told as the
    stop was (`ISiloPlayback.Stopped`). The app's close and Sign out wait for it within the stops' own 3 s. Nothing waits for a second try.
  - A play that was to go on in a new session keeps the old one's place when no new one comes.
  - Home's guess before the server answers (`ResumeRules.Silo`): under 5 %, a play watched for 30 s keeps its card, and a shorter one
    changes nothing. Jellyfin clears a resume point there, and is left as it is.
- **Remove from Continue watching** is `DELETE progress/{id}/position`, as on Jellyfin (the resume point cleared, nothing
  else); its Undo puts the position back with one `sync/progress`. Reset watch progress is the same request.
- **Home's dismissals** (`home/dismissals/{surface}/{id}`, `IHomeDismissals`): dismissing an episode drops every card of
  its show from both rows until it's watched again, and Silo can send the drop to a connected watch service with
  dropped-show sync on. So Remove from Continue watching never uses them. 1.12 (B8) calls them from one explicit entry
  only, on an episode's card in Continue watching or Next up on Silo: **"Hide show from Continue watching and Next up"**,
  whose tooltip (and Narrator's help text) says the rest: "Until you watch an episode of it again. If a watch service is
  connected with dropped-show sync on, the server may tell it you dropped the show."
  - Every card of the show leaves both rows at once. The notice, beside its Undo, says the whole effect, since a click
    straight away never sees the tooltip: "*Show* is hidden from Continue watching and Next up until you watch it
    again. If a watch service is connected, Silo may tell it you dropped the show." Undo (or Ctrl+Z) puts the cards
    back at once and sends the `DELETE`; from the notice, the keyboard goes back with the card (a row's card, DriveIn's
    sign entry, Editorial's Up next line or its hero).
  - The `PUT` names the card and the row it's on: `continue_watching` with the card's `progress_updated_at`, or
    `next_up` with its `series_id` (a next episode taken from Silo's Continue Watching row too, as Silo's own page hides it; 1.23.3 shows it in Next up). The Undo's `DELETE` names the same card and row.
  - A hide the server doesn't take puts the cards back, with a notice that says why: "*server* refused it." (its saved name) for a 4xx,
    "is busy just now. Try again in a minute." for a 429 or 503 (the 1.12 bug hunt's m1), its own problem (its owner
    named) for a 5xx, this PC's words when nothing was sent, "didn't answer." only when it didn't. A Jellyfin server's
    removal keeps 1.11.2's words exactly. When another hide or removal's Undo is on the notice meanwhile, the failure comes first and that Undo stays.
  - The rows are saved as Home's saved page only while the same profile is signed in: one switched while Silo took
    the hide (or a removal) saves nothing as the new profile's Home.
  - Films aren't offered it (their hide would only keep the resume point out of sight; Remove is clearer). Jellyfin
    servers never see the entry.
  - Code: `ViewModels\HomeHide.cs` (the card registry, the hide's record, the words) and `HomeViewModel.Hide.cs`.
- **The Journal's watched mark** is `POST watched/{id}`, which takes no date (Silo dates it now). On a film or episode
  being watched again (watched, with a resume point), Silo records another play and clears the resume point.
- **The budget:** reads a page can do without (a series' Next up, more of the section, the Journal's read) aren't asked
  once the hour's reads are spent or while a pause holds them, as S2's. A request that's never sent (no native session, a
  title with no Silo id, a pause over 10 s) says why (`AnswerTrace.Withheld`, `LoadMessages.NotAsked`), not "the server
  didn't answer".

## Collections (1.12, B5)

`SiloClient.Collections.cs` (`ISiloCollections`, found through the router by `SiloCollections.Of`; none on Jellyfin), on S4's
session. Checked on the QA server on 2026-12-04 as qa-user (and qa-admin for the order), everything made deleted again.

- **Save as a Silo collection.** Silo has no playlists, so on a native sign-in a Nixie collection's Save is "Save as a Silo
  collection" (`CollectionViewModel.SiloSave.cs`): its films and shows, in the order shown, at most 200.
  - Nothing is made until a title Silo has is found (`catalog/items/{id}`; a 404 is one it doesn't have), so no empty
    collection is left on Silo. None found: "Nothing was saved", and nothing is kept.
  - `POST collections` (`name`, `collection_type: manual`) is sent once: it's `non_retryable`, and a retry after a lost
    answer makes a second collection. Then `PUT collections/{id}/items/{content id}` with `{position}` for each title.
  - `position` is each title's place in the order asked. Silo keeps a position as given and lists by it, with no shift
    and no cap (QA server, 2026-12-04; titles of one position go by content id). So a title after a gap, one sent again
    at the end, or one a later save adds lands where it belongs. "The count added so far" would put them out of order.
    The one-request reorder (`PUT collections/{id}/items/order`) needs `If-Match`, which the session doesn't send.
  - Silo takes a show as one title. An episode is 404 `not_found`, so episodes are never sent and the page says they
    were left out. A title Silo doesn't have (404) is left out and counted.
  - A title Silo refused for a short pause (a 429) is sent once more at the end. Any other refusal stops the save part
    way. A stop is kept on this PC beside the saved id (`SavedAsSiloUnfinished`), so after leaving the page or a restart
    the page says "Part of … is in your Silo collections" and Save adds the rest into the same collection. That save
    reads what the collection holds (`collections/{id}/items`) and sends only what it doesn't hold, each at its place.
    The mark is cleared when a save finishes or the collection is gone.
  - A stop Silo refused (401: the sign-in ended; 403: the profile may not) says so plainly, never "press Save again".
  - Offered only when `collections/capabilities` says `state: available` and `allowed` (read once a sign-in, beside the
    page's titles, so the button doesn't jump in). The 1.12 bug hunt's m7: when it can't be read (a busy Silo, a pause,
    no answer) Save is offered all the same, and the "saved part way" note shows; Save's own refusal words speak if the
    profile may not.
  - The earlier save is found again by its id (kept on this PC, as Save as playlist's), else as an empty one of the
    profile's own of the same name (a lost answer: filled, not made again). Own means not shared (another profile's are
    listed only when shared), or made by the acting profile. The 1.12 bug hunt's m6: a same-named one that holds titles is
    another collection (made in Silo's own app): a new one is made.
  - A refusal is said in Nixie's words (`SiloRefusal`): no "Jellyfin", no "your server".
- **Silo's own order.** `GetBoxSets` keeps Silo's order: each library's server collections in the order the server's owner
  set (`collections/server` follows the library's manual order, not the names), then the profile's own and shared ones
  in the profile's order. It was by name. The Collections page's row and its See all show that order, and the See all's
  direction button says "First to last" on Silo (A to Z on Jellyfin).
- **Not done:** a saved filter as a Silo smart collection. Silo's `query_definition` is untyped in the OpenAPI (`{}`), so
  mapping Nixie's filters onto its rules isn't cheap; left for later.
- **Checks:** `SiloCollectionSaveTests` (the client, the page, the order), `LiveSiloCollectionsTests` (opt-in, the QA
  server), and the fake's routes in `tools\ui-harness\fakeserver\silonative_collections.py`. The 1.12 bug hunt's m8: the
  fake answered `collections/server` 404, so the order never ran in the harness; it now lists each library's box sets in
  an owner's order that isn't the names' (`silonative_items.server_collections`), and the gate's `silo112-collections`
  row checks the Collections row against it.

## The watchlist (1.12, B6)

`SiloClient.Watchlist.cs` (`IWatchlist`), on S4's Home session (its budget, pauses, mappers and ids). `Watchlists.Of` finds it
on a native sign-in only: on Jellyfin, or with no native session, there's no row, mark, menu entry, filter or sort, and
nothing is asked.

- **The list** is `GET watchlist` (catalog cards, newest entry first; Silo leaves out a show watched to the end), in pages of
  100, at most 1,000. Pages after the first are optional reads (not asked once the hour is spent). The 1.12 review: the
  list read is kept in memory 10 minutes; a write of the user's own, a live update or R asks again. Home's row reads only
  the pages its 40 newest need (one page; Silo lists the newest first), and See all reads the rest when it opens. The
  library reads the list only for the "Added to watchlist" sort, once a visit (the filter needs only the cards' marks).
  A read of the whole list kept answers Home's row with no request.
- **The marks** (`SiloWatchlistMarks`, on the catalog session, so a sign-out takes them) come from every card the mapper
  reads (`user_state.in_watchlist`), the list, the writes and live updates. A card shows "On your watchlist" only when
  its title is known to be on it. A change raises `Watchlists.Changed` only when what a card shows changes.
- **Writes:** `PUT`/`DELETE watchlist/{id}` for a film or show (Silo lets them be repeated, so one is asked again after a
  short pause); `PUT`/`DELETE watchlist/titles/{movie|series}/{tmdb id}` for a title by TMDb id, sent once (Silo:
  "automatic retries are unsafe", since an add may request the title). A title the library has goes onto the library's
  watchlist, and Silo answers its `item_id`.
- **Where it shows:** Home's "Your watchlist" row after Up next in all four themes (in Home's saved page, so it paints at
  once); the mark on every card kind, bottom left (in the library's list view, the glyph beside the watched check; in
  Editorial's list form, "On your watchlist" in words at the line's end: the 1.12 bug hunt's q3); "Add to watchlist" and "Remove from watchlist" in a film's or show's
  menu, with an Undo; the library's "On your watchlist only" filter and its "Added to watchlist" sort. The sort is a key
  of Nixie's own (`LibraryBrowse.WatchlistOrder`): the library sorts on this PC and the key is never sent.
- **Discover's titles the library doesn't have:** a trending collection's page (Trending, Popular, Most anticipated, Box
  office, and Home's "Trending on this server") lists the titles of its lists this server doesn't have, up to 40, each
  with "Add to watchlist". They're matched on this PC from the lists already read; one read of `watchlist/titles` says
  which are on it already. Silo moves an entry to the library's watchlist when the library gets the title, so it shows on
  Home then.
- **Only where the server keeps them:** Silo keeps such titles only while it takes requests. `GET requests/status`
  (`FeatureStatus`) says so in `watchlist_titles_supported`; when it is false, every `watchlist/titles` operation answers
  409 `capability_disabled` (requests off on the server, as on the QA server) or 403 (the profile may not request).
  `SiloClient.TitleRulesAsync` reads the status once per sign-in (kept 10 minutes; a refused add of such a title asks
  again). The section stays hidden when the titles aren't kept, or the status can't be read. Where `watchlist_requests`
  is true, an add also requests the title, so the line, the button ("Add and request") and the notice say so.
- **Never to a profile with age limits:** these titles carry no rating Nixie can hold against the profile's limits
  (`ProfileLimitsAsync`), so the section stays hidden for a profile with any limit, or one whose limits can't be read.
- **Read again right before an add:** an add reads the request status again first, without the cache. If what an add
  does has changed since the page came (requests turned on or off, titles no longer kept), nothing is sent: the notice
  says what an add does now, and the section follows.
- **Its request:** a title's `request` (`RequestMediaState`) gives the profile's own request (`requested_by_viewer`)
  and its `state`. `deleteWatchlistTitle` withdraws the request the watchlist made "while nothing has been sent", so:
  - a title on the watchlist says what taking it off does, before and after: "withdraws the request" while it's
    pending; "it stays" once it's past pending;
  - a removal has no Undo, since putting it back would request it again;
  - an add that requested the title has an Undo only while its request is pending, and the Undo reads it again first.
    Once it's past pending, nothing is sent and the notice says why. An add whose request went on at once has no Undo.
- **Refusals:** a 409 says the server isn't taking requests; a 403 says it doesn't allow it for this profile (never
  "check this PC's connection"). A watchlist Undo that fails says so in its own words. The 1.12 bug hunt (M1): a
  library title's add, removal or Undo says "*server* refused it." for another 4xx and "is busy just now. Try again in a
  minute." for a 429 or 503 (`AnswerTrace.Busy`, `ItemUserData.SiloRefusedText`); "check this PC's connection" only when
  a request got no answer.
- **Saved filters** keep neither the watchlist filter (a live list) nor its sort. The 1.12 review (Major): with the watchlist
  filter on, Save as collection saves the titles shown (films and shows, at most 200, in the order shown) to the profile's
  Silo collections instead, and its flyout says so before Save ("A collection on this PC can't keep ..."); the window's
  notice says what Silo kept, and the flyout Silo's refusal. Without it, the filters are kept on this PC as before.
- **Home catches up:** Home listens for changes only while it shows, and a fresh saved page skips its reads. So every
  change bumps `Watchlists.Version`; Home notes the version its row was read at (and, in this run of the app, the one the saved
  page was written with), and when Home shows again, opened or by Back, a newer version reads the row again, behind what
  shows.
- **Live:** a `user_state.changed` frame with `change` `watchlist` (or `in_watchlist`) notes the mark from the frame's
  `in_watchlist`, or reads the title when the frame has no flag.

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
Friends' suggestions (`SuggestionNames`) read the limits once a visit of the Friends page, limited or not, and name only what an index
read under limits as strict holds. The Jellyfin layer's `UserPolicy` has no field for the limit (silo-server
`internal/jellycompat/handlers_auth.go`, `userPolicyResponse`; its `AuthenticationProviderId` is `silo-local`), so there no
suggestion is named unless a kept native session of the same profile says that it has none.

**One whole read.** On a native sign-in the titles' own pages carry Silo's facts (keywords, networks, scores), collected
by `SiloIndexReads.BeginFacts`. So 1.10's second, native whole read (`SiloCatalogRead.WholeAsync`) and its read of what was
added are never made. `LibraryIndex.NativeDue` asks only Silo's recommendations, and box sets are asked behind each whole
titles read. A read of what was added lays its titles' facts over the index's.

**Keywords a list doesn't send (1.22).** Some servers send no keywords in their lists. A card with none gets the matchable
keywords its own summary says (`SmartCollections\SummaryKeywords.cs`), with no request. They are guesses, kept apart from the
server's (`Guessed`, not `Tags`): the keyword rows, the categories and the holiday rows read them; More like, the Spotlight,
search and the cards don't. A word with an everyday meaning needs a second sign (another phrase, or a genre that fits). The
server's own keywords win, and those the index already had are kept when many titles lose theirs in one read: a fifth or
more of those that had some, and at least 20 titles or more than half of them (`KeepKnown`, on both the titles' read and the
native step's). Fewer are corrections, and go. A small read of what was added can't always tell; the day's whole read does.

**Franchises a server doesn't name (1.22).** A film's franchise is its box set's TMDb id. A server whose box sets are off sends
none, so Franchises and Next in are made from the titles there (`SmartCollections\TitleSeries.cs`), with no request: numbered
titles and titles that share the words before a colon, a dash or "and the", each backed by the films' people, studios, genres
and years; or that begin with the same two telling words, with one person in every one of them. A wrong series is worse than a
missed one: a studio alone never makes a pair, and a heading that says who shows its films ("... Live: ") is no series. With box
sets on, they are asked a hundred films a day, so a series stays until one of its own films has a TMDb collection; it is that one
from then on, with the films not asked yet, and a pin on it moves along. (On Jellyfin they are off once 1 % of the films name one.)

**What is on Collections stays while it is looked at (1.22).** The award lists this PC keeps are read before the page is first
made, with no request (`OutsideLists.KeptAsync`, waited for 1 s at most). A page made again in the same visit keeps This week's
collections in their places; one that is gone gives its place up, and the Spotlight and the trending list still come in.

**A picture that doesn't come (1.22).** It is asked for again after 5 s and after 30 s more, while its card shows; a card with
none says its title. When a page is left, one line counts its blank cards (`[pictures]`; counts, no titles).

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

## Seasonal picks (B7, 1.12)

Nixie's holiday rows (Christmas, Thanksgiving, Halloween: `SeasonalBuilder`) were made of TMDb keywords alone, so a library
with no tags had none. On Silo, the titles of Silo's own Seasonal Picks row join them (`SmartCollections\SiloSeasonal.cs`).
Silo's row is curated public lists (MDBList's), which Silo downloads and matches on the server (its
`docs/architecture/seasonal-picks.md`). Nixie asks only Silo: no outside service, and nothing is written.

**The read** (`SiloSeasonalRead`), behind the recommendations' step of the index's native step (`LibraryIndex.SeasonalStep`):
1. `GET /api/v2/sections/seasonal-themes`: the holidays Silo's rows can follow. It answers whether Silo has any of Nixie's three, and
   gives each one's name and its vibes' row titles. A 403 or 404 (a Silo without it) ends the read as done, with no other request.
2. `GET /api/v2/profile/sections/settings`: the profile's Home rows as it sees them. The `seasonal_themed` ones it shows are read,
   at most 4: a row it hid (`hidden: true`) is passed by, and one it removed isn't listed. Each row's `config` says which holidays it
   follows: `enabled_themes`, else Silo's older single `theme`.
3. `GET /api/v2/home/sections/{id}/items?image_size=small`: each row's cards.
   - The row's holiday comes from its `title_key`, `home.section.seasonal.<theme>.<vibe>`.
   - A row whose title an administrator typed has no key, so its title is matched against a vibe's title or the holiday's name.
   - A row out of season has no cards ("Seasonal Picks", `home.section.seasonalPicks`: the QA server in December), and a row on
     another holiday (New Year, Valentine's) is passed by.
   - Its cards are tied to the index's titles by provider ids (`SiloIdMap`), in Silo's order.

**When:** only while one of Nixie's own windows is open on the PC's date (October; 1 November to Thanksgiving Day; 20 November to
31 December). The rest of the year, no request is made.
- A read settles its local day when Silo's row was on a holiday whose Nixie window is open, or when no row Silo shows follows one
  (nothing to wait for). The next is then due on the next local day.
- Otherwise Silo's row hasn't moved on yet, and the next read comes 3 hours later at the earliest
  (`SiloSeasonalRead.Again`). Silo's days are its server's (UTC by default), so on Pacific time, at 1 AM on 1 December, its row is
  still on Thanksgiving.
- A read that fails waits half an hour from its try.
- While In season is off (Settings > Collections), nothing is asked, and a read under way stops between its requests and lands
  nothing (rule 9). What was read stays saved, unused while the rows are off, so turning it back on the same day uses that day's
  picks and asks nothing.
- While the session is another profile's (`RecsProfile`), nothing is asked and the kept picks go.
- Every request counts in the account's budget, and a refused session stops the read.

**Kept:** in the saved index (`SiloIndex.Seasonal`), by holiday. A holiday's picks stay until Silo's row is on that holiday again,
and at most 400 days. So Nixie's windows, which open before Silo's (Christmas on 20 November, Silo's on 1 December; Thanksgiving
on 1 November, Silo's on the 22nd), use last season's picks until Silo's row moves on.

A read that finished takes away the picks of a holiday no row Silo shows follows any longer: the holiday not enabled, the row hidden
or removed, or a route this Silo hasn't (403 or 404). Nixie's row is then its own again, with no "With Silo's picks". A read that
stopped (no answer, a 5xx, a refused session) keeps them. A row whose config isn't given is taken to follow every holiday Silo offers.

**The rows:** each holiday's own titles (its keywords; Halloween's horror films too) and Silo's picks, each title once. Nixie's
window and order stay: not started first, then started, then finished, each best first. With at least 3 titles a row is made, as
before. When Silo's picks add titles to those shown, the reason's second fact is "With Silo's picks", and the Collection page's line
names "Silo's seasonal picks". Not interested titles leave the row as before (`NotInterestedTitles`).

**What the QA server can't show:** its 7 public-domain films and 2 shows aren't on Silo's Christmas lists, so in December its
row has no cards. `LiveSiloSeasonalTests` (opt-in, `NIXIE_LIVE_SILO=1`) checks the mechanics there: the three requests, Nixie's three
holidays offered, and the read finishing. The fake's `native_seasonal` (`silonative_seasonal.py`) covers a row in season, an
administrator's title, out of season and no holidays route.

## Ratings (B4, 1.12)

`Services\SiloClient.Ratings.cs` (`IServerRatings`), `Journal\JournalRatingsSync.cs`, `SmartCollections\RatedTitles.cs`. Silo
refuses Jellyfin's `UserData.Rating` (audit item 11), so on a native sign-in the Journal's rating of a film or a show is Silo's
own. What the QA server answered (2026-12-04):

- `PUT /api/v2/ratings/{id}` with `{"rating": n}`, n 1 to 10 (0 or 11 is a 422), and `DELETE` (a clear; one not rated is a 204
  too). Both 204. Films and shows only: a season's or an episode's is a 404. The OpenAPI marks both `non_retryable`, so
  each is sent once (the 1.12 bug hunt's q1): a pause Silo asks for leaves it owed, sent at the next sync.
- `GET /api/v2/ratings?limit=&cursor=`: the profile's ratings, the most recently rated first, `{items: [{item_id, rating,
  rated_at}], page: {has_more, next_cursor}}`, limit 1 to 200. `GET /ratings/{id}` is a 404 for a title not rated. A title's
  detail carries `user_rating`.

**The Journal.** A film's or a show's rating is sent at every change, a clear too, whatever "Send my star ratings to Jellyfin"
says (the Diary's settings show a note in its place on Silo). One save of a title at a time: two quick clicks go one after the
other, the latest last (the rating panel saves in turn, and so does `JournalService`). One Silo doesn't take is kept on this
PC and owed (`pending_actions`, action `rating`, one an item), and the window says so, in words that follow what Silo
answered (the 1.12 bug hunt's q2): it refused it (a 4xx), it's busy (a 429 or 503), it had a problem (a 5xx), or "once
Silo answers" only when it didn't. A season's or an episode's stays on this PC.

Each Journal sync (the start of a session, the Diary's Sync, and after a play's report once the server answers again) reads
Silo's list first, then:

- an owed rating older than Silo's rating of the title (set in Silo's own app since) gives way to it; the others are sent, the
  value held then. A drain never sends one: it waits for the list.
- one Silo has refused 20 times stays on this PC, owed and not tried again, and the window says once "Silo didn't take your
  rating of Heat. It stays on this PC; change it to send it again." A change gives it a fresh try. It is never deleted
  because Silo refused it.
- each of Silo's ratings is taken; a film or show rated here and no longer on Silo was cleared there and goes here too.
- a title rated here after the list began to be read, or whose save is under way, is left as it is here: its own save sends
  it. The list is laid over only the rows still as they were when it was asked for (`JournalStore.ApplyServerRatings`).

**One read a day (1.12 review).** The list is read at most once a local day per profile, and the Journal and the index share
that read (`SiloRatingsDay`, held by the app's one `SiloClient`, keyed as the index is): the first to need it reads it, the
other waits for that read or uses it, and it stays in memory for the day. Nixie's own changes, each still sent at once, are
laid over it, so neither takes one back; a read a change crossed, a profile switch cut across, a failure, or a 404 or 403
("none" for the index) is never kept. The sign-in's sync and the one after a play's report, once the Journal has synced
today, use the day's list kept in this run, else only send what this PC owes (a restart the same day reads nothing). The
Diary's Sync reads the list again.

Not on the journal's first sync with Silo (no `ratings_synced.<profile>` in its `settings`): what only this PC has (rated
before 1.12) is sent up, and the newer of two ratings wins. Nor from a list longer than 25 pages (read in part). The marker
lives in `settings`, so the journal's schema stays 2 and an older Nixie still opens it. On a Jellyfin server nothing changes.
On a Silo sign-in the Diary's words name Silo, never Jellyfin (its status, the Sync button's name, the date notes, the "not
told yet" mark, the delete dialog, a sync's error).

**Made by Nixie.** The index reads the ratings on their own path, apart from Silo's recommendations, so they count whatever
More like and For fans of say: one cursor-paged read of `/ratings` once a local day after a whole native read, none when it
isn't due, and a read that brings the same ratings makes no page again (`SiloIndex.Ratings`, `SiloRatings`; each title by its
content id, every copy). A rating the Journal sends or its sync brings is laid over the index at once
(`LibraryIndex.LayRatings`, as a Not interested mark is), until the next read of the ratings. Four stars and up
(8 or more) is **liked**: an anchor (`AnchorWhy.Liked`), dated by the later of its rating and its last play, so one rated
today comes first and makes a More like; More from says "You gave Arrival 4½ stars". Two stars and under (4 or less) is
**disliked**: no anchor, played or not, and left out of every Made by Nixie collection as one marked Not interested is
(`NotInterestedTitles.LeftOut`). The scores between change nothing.

**My rating.** The Library's Sort and the Collection page's Order offer "My rating" on a native sign-in (`IMyRatings`, the
Journal's ratings): highest first, lowest first when turned, the titles not rated last either way. It is kept across Back;
a kept "My rating" of a sign-in that no longer offers it opens by title (the Library) or in the collection's own order. In
the Library it is kept under `ItemSortBy.IsFavoriteOrLiked`, a key no sort here uses and no server is asked to sort by.

## More of Silo's own (1.13, silo2)

Data first, with the smallest hook in today's pages (the home and foryou streams build on the data: HANDOFF's "For
home/foryou" names each). Native sign-ins only; a Jellyfin sign-in asks none of it (`tools\gate\manifest\silo2113.psd1`'s
`silo2113-jellyfin`). What the QA server answered (2026-12-09):

- **Rows** (`SiloShelves.cs`, `SiloClient.Shelves.cs`, `ISiloShelves`): `GET /recommendations/watch-tonight` (limit 1 to 20;
  `is_cold`), `/recommendations/popular` and `/recommendations/recently-added` (1 to 50), and `/favorites` (the profile's).
  One page each, each title once (films, shows and episodes; a season's card left out), a card Silo marks `not_interested`
  left out. A 404 or a failure is null: Home keeps what it shows. Home (`HomeViewModel.SiloShelves.cs`) shows them after the
  watchlist, 20 cards a row with See all holding the page, saved with the page (`HomeSnapshot.SiloRows`), in all four themes.
- **The profile's layout** (`SiloHomeLayout`): `GET /profile/sections/settings?scope=home`, optional (403 or 404: none). A row
  is hidden only when every section of its kind is; placed rows sort by `position`, a row with no section follows the row
  before it in Nixie's order. Today it hides the watchlist and "New in" by media scope, orders Silo's own rows, and shows
  "Your favorites" only where the profile has a `favorites` section. A row shown again on Silo comes back at the next read.
- **Not interested** (`SiloClient.NotInterested.cs`): `GET /capabilities/not-interested` once a sign-in; a card's
  `user_state.not_interested` is kept by content id (`SiloNotInterestedMarks`, the catalog map's), so the menu offers it from
  the card with no index; `PUT`/`DELETE /not-interested/{id}` (films and shows); the socket's `user_state.changed` with
  `not_interested` lays it over at once. `SiloClient.NotInterestedChanged` drops the title from Silo's rows. The index's mark
  still wins where the index has the title (Made by Nixie, Because you watched).
- **Watch history** (`SiloClient.History.cs`, `WatchHistoryGrid.cs`): `GET /history` (cursor pages, newest first; each card's
  `watch`: the item watched, when); at most 5 pages of 100 in the grid. `POST /history/remove` `{targets: [{content_id,
  scope: "item"}]}` is `non_retryable` and can't be undone on Silo: sent once, after a confirm. The page opens from the
  account menu, lights no top-bar section, and says when it's empty or couldn't be read.
- **A show's audio** (`SiloClient.AudioPrefs.cs`, BRIDGE.md 4 and 7: `get_audio_pref`, `set_audio_pref`): `GET`/`PUT
  /audio-prefs/{series_id}`, a 404 for none. Silo keeps `audio_language` in its two-letter form ("jpn" comes back "ja") and the
  `track_signature` as sent; the backend matches a language in any of its forms ("ja", "jpn", "pt-BR", "por"). Per show,
  never per library (the qol stream's): the newer of Silo's and this PC's kept choice is tried first, and one that matches
  none of the episode's tracks gives way to the other; this PC's when Silo can't be read. Picks are sent one at a time,
  the last last.
- **Title standings** (`SiloClient.Allowances.cs`): `GET /capabilities/title-allowances` once a sign-in (a household manager's
  only), then `/catalog/items/{id}/title-allowances`: each other profile `within_limits`, `allowed`, `above_limit` or
  `no_library_access`; a 403 stops the asking for the sign-in. `SiloTitleAllowances.Line` words the hidden ones; not yet
  placed on the title pages. A limited profile's title page that Silo answers 404 says it may be above the profile's limits
  (`LoadMessages.CouldNotLoadTitle`), not only that Silo lost it.

## The profile's own settings (1.16; Settings and the players since 1.21)

`Settings/SiloProfileSettings.cs` and `SiloClient.ProfileSettings.cs` (`ISiloProfileSettings`), shown by `SettingsViewModel.Silo.cs`
and followed by the players through `SessionInfo.CurrentUser`'s configuration.

- **Settings > Audio and subtitles (1.21)** says under each setting where its value comes from: "Only on this PC.", "From your Silo
  profile.", "From your Silo profile, as last read." or "Nixie's default." A change stays on this PC; "Use profile's" takes it
  back. Only **Save to Silo profile** writes to Silo. Forced subtitles are part of the Subtitles choice, so five keys are four settings.
- **The players (1.21):** what this PC keeps is in force from the sign-in, and Silo is read 5 s later, never beside the first
  screen's reads. Silo picks a play's tracks by the profile's settings and doesn't know this PC's, so a start names the tracks
  itself when this PC has its own languages or subtitles (`SiloTrackChoice`). A track picked for the play, or kept for the show,
  still comes first. A language the file lacks leaves the audio to Silo.
- **A commentary nobody picked** (1.25.3, `AudioNames`): Silo's own pick (`effective_audio_track_index`) can be one, by a flag in the
  file or a choice saved earlier. Then the start names the normal audio; otherwise it names nothing, as before. The name is read from
  `embedded_title` first: `title` is Silo's own line for the track. A commentary picked in the player is never sent to
  `audio-prefs` (BRIDGE.md §4). On the QA Silo every title answered the field, each with one audio track, so how Silo picks
  among several has not been seen.

- **The routes and keys are Nixie for TV's** (its `SiloPreferences`, on the QA server since TV 1.1). Desktop met them
  on the QA Silo in the 1.21 hunt (2026-12-21). `GET /settings/values/effective?keys=...` (repeated `keys`) answers `{revision, items: [{key, value, source}]}`;
  `PUT /settings/values/{key}?scope=profile` takes `{value}`; `DELETE` takes the profile's own value away (404: it had none).
- **`source`** is `profile`, `default` or `profile_device`: a value set for one device beats the profile's there. Each setting's
  line says which. A save that isn't what Silo then has in force is named (`SiloSettingsSaved.Overruled`), and this PC's choice stays.
- **Five keys:** `playback.audio_language`, `playback.subtitle_language` (null: no preference), `playback.subtitle_mode`
  (`auto`, `always`, `off`), `playback.show_forced_subtitles`, `playback.auto_play_next`. Silo has about 77 settings; the other
  names and values aren't in either repository, so none is guessed.
- **Words:** `auto` reads as Smart, and Default and Smart both save as `auto`; this PC notes which one it
  saved (`AutoIsDefault`), so Default stays Default here. `off` is Only forced with forced subtitles on, None
  with them off. "ja" reads as "jpn", "fr" as the pickers' "fre"; "fre" is sent as "fra". `x-silo-original` reads as no preference.
- **Which wins, setting by setting:** this PC's own choice, the profile's value as Silo resolves it, Nixie's default. When Silo
  can't be read, the copy last read stands in for the whole answer. A failed read never changes the copy.
- **A save** sends only what changed and drops this PC's own choice of what Silo took. A setting Silo refuses is named
  (`SiloSettingsSaved.Refused`), and this PC's choice of it stays. Subtitles that need two keys count as saved when both are.
- **Kept** in `SiloPreferences\<key>.profile.json`, per server and profile. The file from before 1.16 (`<key>.json`) is read as this
  PC's own choices where it differs from the old defaults; what nobody touched follows Silo (so Default becomes Smart where
  the profile says `auto`). That file is left as it is.

## The connection-speed check (1.21)

Settings > Playback > Check speed (`ConnectionProbe`, `ConnectionSpeedCheck`). Jellyfin is read through its own
`GET /Playback/BitrateTest`. **Nixie knows of no such route on Silo, so none is guessed:** pictures the pages already have
addresses for are read again, six at a time, from Silo's own address only and with no token. A Silo that hands out TMDb's
addresses has too few of its own, so one title's seek-bar preview sheets are read instead (up to 8 titles are asked). Small
files spend part of their time waiting, so a fast link can read low. With neither, it says it couldn't measure.

## Who owns each member

`SiloClient`'s members by owner. "stub" means stubbed for good: it never throws and is never made native. "local" means
answered on this PC, with no request and no throw. Overloads
carry their parameters. The table is read by `SiloClientTests`, so keep one row per owner, with the members in
backticks. A stream marks the members it made native by naming its row `S2 native` (the test then checks they never throw
`SiloNotNativeYet`).

| Owner | Members |
|---|---|
| S1 native | `Initialize`, `Logout`, `LeaveSession`, `GetCurrentUser`, `SaveUserConfiguration`, `Authenticate`, `ApproveQuickConnect` |
| S2 native | `GetItems`, `GetLibraryItems(BaseItemDto, int, int, bool, CancellationToken)`, `GetLibraryItems(BaseItemDto, LibraryOrder, int, int, bool, CancellationToken)`, `SortsLibraryBy`, `WaitOutPause`, `GetShuffleTitles`, `GetSimilarItems`, `GetLocalTrailers`, `Search(string)`, `Search(string, IReadOnlyList, int)`, `SearchPeople`, `GetSearchItems`, `GetPersonItems`, `GetPersonEpisodes`, `GetItem`, `GetAncestors`, `GetSeriesEpisodes`, `GetSeasonEpisodeFiles`, `GetUserViews`, `GetUserViewsOrNull`, `GetLibraryCounts`, `GetUserLibraries`, `GetFilters`, `GetItemAsync` |
| S3 native | `GetLibraryIndexPage`, `GetLibraryPeoplePage`, `GetLibraryIndexPageSavedSince`, `GetLibraryTitleCount`, `GetPlayedLatelyPage`, `GetFavoritesPage`, `GetPlayedEpisodeCount`, `GetUserDataByIds`, `GetPeopleByIds`, `GetLibraryTextPage`, `GetTextByIds`, `GetIndexCheck`, `GetPlayedEpisodesPage`, `GetItemsByIds`, `GetPlayedEpisodesAsync` |
| S4 native | `GetContinueWatching`, `GetNextUp()`, `GetNextUp(BaseItemDto)`, `GetLatestItems`, `GetNewestAll`, `ResetProgress`, `SetResumePosition`, `SetIsFavorite`, `SetPlayed`, `SetUserData`, `SetPlace`, `GetItemCollections`, `GetBoxSets`, `GetUserDataAsync`, `MarkPlayedAsync`, `SetRatingAsync` |
| S5 native | `GetMediaUrl`, `GetStreamUrl`, `GetTrickplayImage`, `Playing`, `Progress`, `Stop(PlaybackStopInfo)`, `Stop()`, `GetMediaSegments`, `GetSubtitleText` |
| local | `GetCultures` |
| stub | `GetImage`, `EndpointInfo`, `GetMediaFolders`, `GetDirectoryContents`, `GetVirtualFolders`, `DeleteItem`, `CreateLibrary`, `DeleteLibrary`, `RenameLibrary`, `GetPlaylistItems`, `GetPlaylists`, `CreatePlaylist`, `IsOwnPlaylist`, `UpdateCapabilities`, `SearchHints`, `GetControllableSessions`, `BitrateTest`, `IdentifySeries`, `IdentifyMovie`, `ApplyRemoteResult`, `UpdateMetadata`, `GetExternalIdInfo`, `GetMetadataEditorInfo`, `GetParentalRatings`, `GetImages`, `DeleteImage`, `GetImageProviders`, `SearchImages`, `UpdateImage`, `SearchSubtitles`, `DownloadSubtitle`, `DeleteSubtitle`, `RefreshMetadata`, `GetCountries`, `CreateMediaSegment`, `DeleteMediaSegment`, `GetSystemInfo`, `GetSystemStorage`, `GetActiveSessions`, `GetReleases`, `GetActivities`, `GetAllActivities`, `GetUsers`, `GetUser`, `CreateUser`, `DeleteUser`, `UpdatePolicy`, `ChangePassword`, `ResetPassword`, `GetScheduledTasks(bool?)`, `GetScheduledTasks()`, `RunTask`, `RunScheduledTask`, `Restart`, `Shutdown`, `ScanAllLibraries`, `GetConfiguration`, `GetXbmcMetadata`, `SaveXbmcMetadata`, `GetMetadata`, `SaveMetadata`, `SaveConfiguration`, `TrySaveConfiguration`, `GetTranscodeOptions`, `SaveTranscodeOptions`, `GetAvailableInfo`, `SaveLibraryOptions`, `PlayOnSession`, `TogglePlayPause`, `Stop(string)`, `ObserveWebSocket`, `GetSyncPlayGroups`, `CreateSyncPlayGroup`, `StartSyncPlayGroup`, `JoinSyncPlayGroup`, `LeaveSyncPlayGroup`, `SignalReadyForSyncPlay`, `SignalPauseForSyncPlay`, `SignalPingForSyncPlay`, `SignalUnpauseForSyncPlay`, `SignalSeekForSyncPlay`, `SignalNewPlaylist`, `SyncTime`, `SendMessage`, `GetPlaybackHistoryAsync`, `GetContinueWatchingAll`, `GetNextUpAll` |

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
7. **The Jellyfin websocket (1.12.2):** a native sign-in never reaches `JellyfinClient`, so its socket can't wait for the next
   `Initialize` to stop. It stops at Sign out (`Logout`, first), and whenever another sign-in takes over while it runs
   (`HomeCache.SigningIn` of another server or user, or of any kind but Jellyfin). 1.12.0 kept redialling the old Jellyfin
   server with the ended token after a sign-out and a native sign-in (`JellyfinSocketSwitchTests`, the gate's `sess-switch`).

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
  - `watchlist` (1.12, B6) notes the title's watchlist mark from the frame's `in_watchlist`, or reads the title when the
    frame has no flag. Every title read for a frame notes its `user_state.in_watchlist` too.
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
