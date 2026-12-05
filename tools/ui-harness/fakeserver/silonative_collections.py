"""Nixie 1.12 (silo, B5): the silo-native profile's own collections, written: what "Save as a Silo collection" asks of Silo's own API.
Shaped by the OpenAPI and as the local Silo QA server answered (8290, qa-user, 2026-12-04). Routed from silonative_items.route.

- GET /collections/capabilities (getCollectionCapabilities): state "available" and allowed true, with the QA server's other fields.
  Mode native_collections_state: another state ("disabled", "not_configured", "unsupported"); native_collections_allowed false: not
  allowed for this profile.
- POST /collections (createCollection, non_retryable): {name (at least 1 character), collection_type ("manual" or "smart"), and the
  optional is_shared, include_in_server_collections, query_definition, display_query_definition, sort_config, poster_source_url}: 201
  with the PersonalCollection (item_count 0). An empty name is 422 out_of_range at body.name; a field outside the schema is 422
  unknown_field; a smart one is 422 here (the fake keeps no rules). Mode native_collections_create: that status for every create (403,
  500, 503 with Retry-After 1).
- GET /collections/{id} (getCollection): the collection, or 404 not_found.
- PUT /collections/{id}/items/{item_id} (addCollectionItem, non_retryable): {position (an integer, at least 0)}, required; 204. A film or
  a show is taken (a show is one title); an episode, a season or an unknown title is 404 not_found "Item not found" (the QA server); a
  title the collection holds already stays where it is (204). A position is kept as given, with no shift and no cap, and the collection's
  titles are listed in position order (the QA server, 2026-12-04; there, titles of one position go by content id). Mode
  native_collection_item_fail: that status for the n-th add on (native_collection_item_fail_after, default 0).

What it made is the account's like the seeded ones (silonative_items.collections_data): GET /collections lists it, its items page, and
catalog?source=user_collection reads it.
"""
import time
import uuid

import silonative as sn
import silonative_items as items

CREATE_FIELDS = {"name", "collection_type", "is_shared", "include_in_server_collections", "query_definition", "display_query_definition",
                 "sort_config", "poster_source_url"}


def capabilities(outer, h):
    h.route = "native-collections-capabilities"
    if items._unknown(h, "none"):
        return
    return sn.ok(h, {"revision": "fake-b5", "state": sn.mode(outer, "native_collections_state", "available"),
                     "allowed": bool(sn.mode(outer, "native_collections_allowed", True)), "groups": False, "login_sharing": True,
                     "imports": False, "import_sources": [], "artwork": False, "item_reorder": True,
                     "display_filter_fields": ["type", "watched"],
                     "display_filter_presets": {"watched": ["all", "watched", "unwatched"], "media": ["all", "movie", "series"]},
                     "collection_default_sort": True, "collection_sort_preferences": False, "effective_collection_sort": True,
                     "sort_preference_kinds": [], "create_description": False, "mdblist_search": False,
                     "schedule_time_zone": {"utc_offset": "+00:00", "abbreviation": "UTC", "name": "UTC"}, "sync_schedule_editable": False,
                     "contains_item": True, "preview_posters": False, "poster_collages": True})


def create(outer, h):
    h.route = "native-collections-create"
    refused = sn.mode(outer, "native_collections_create")
    if refused:
        if int(refused) == 503:
            return sn.problem(h, 503, "unavailable", "Try again shortly", headers={"Retry-After": "1"})
        return sn.problem(h, int(refused), "forbidden" if int(refused) == 403 else "internal")
    body = h._body()
    if sn.unknown_body(h, body, CREATE_FIELDS):
        return
    name = body.get("name")
    if not isinstance(name, str) or len(name) < 1:
        return sn.invalid(h, "body.name", "out_of_range", "expected length >= 1")
    kind = body.get("collection_type", "manual")
    if kind not in ("manual", "smart"):
        return sn.invalid(h, "body.collection_type", "invalid_enum", "expected value to be one of \"manual, smart\"")
    if kind == "smart":
        return sn.invalid(h, "body.query_definition", "invalid", "the fake keeps no smart rules")
    data = items.collections_data(outer)
    cid = str(uuid.uuid4())
    made = sn.iso(time.time())
    with sn._lock:
        data[cid] = {"name": name, "items": [], "positions": {}, "created_at": made}
        n = list(data).index(cid)
    return sn.ok(h, items._collection_dto(outer, cid, data[cid], n), status=201)


def one(outer, h, cid):
    h.route = "native-collection"
    if items._unknown(h, "none"):
        return
    data = items.collections_data(outer)
    col = data.get(cid)
    if not col:
        return sn.problem(h, 404, "not_found", "Collection not found")
    return sn.ok(h, items._collection_dto(outer, cid, col, list(data).index(cid)), headers={"ETag": '"%s-%d"' % (cid, len(col["items"]))})


def add(outer, h, cid, content_id):
    h.route = "native-collection-add"
    col = items.collections_data(outer).get(cid)
    if not col:
        return sn.problem(h, 404, "not_found", "Collection not found")
    st = sn.state(outer)
    with st.lock:
        n = getattr(st, "collection_adds", 0)
        st.collection_adds = n + 1
    fail = sn.mode(outer, "native_collection_item_fail")
    if fail and n >= int(sn.mode(outer, "native_collection_item_fail_after", 0)):
        if int(fail) == 429:
            return sn.problem(h, 429, "rate_limited", headers={"Retry-After": "1"})
        return sn.problem(h, int(fail), "internal")
    body = h._body()
    if sn.unknown_body(h, body, {"position"}):
        return
    position = body.get("position")
    if not isinstance(position, int) or isinstance(position, bool) or position < 0:
        return sn.invalid(h, "body.position", "out_of_range", "expected number >= 0")
    item = items.item_of(outer, content_id)
    if not item or item["kind"] not in ("movie", "series"):
        return sn.problem(h, 404, "not_found", "Item not found")
    with sn._lock:
        positions = col.setdefault("positions", {i: k for k, i in enumerate(col["items"])})
        if item["Id"] not in positions:   # held already: it stays where it is
            positions[item["Id"]] = position
            order = {i: k for k, i in enumerate(col["items"])}
            col["items"] = sorted(positions, key=lambda i: (positions[i], order.get(i, len(order))))
    return h._send(204)


def route(outer, h, method, r):
    """The collection writes and reads B5 added. True when answered."""
    if r == "/collections/capabilities" and method == "GET":
        capabilities(outer, h)
        return True
    if r == "/collections" and method == "POST":
        create(outer, h)
        return True
    m = items.re.fullmatch(r"/collections/([^/]+)", r)
    if m and method == "GET" and m.group(1) not in ("capabilities", "server", "templates", "order"):
        one(outer, h, items.urllib.parse.unquote(m.group(1)))
        return True
    m = items.re.fullmatch(r"/collections/([^/]+)/items/([^/]+)", r)
    if m and method == "PUT":
        add(outer, h, items.urllib.parse.unquote(m.group(1)), items.urllib.parse.unquote(m.group(2)))
        return True
    return False
