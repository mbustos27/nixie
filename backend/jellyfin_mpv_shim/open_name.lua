-- FluentFin MPV (1.22.1): the name mpv holds for a file is not the address
-- it opens. See open_name.py.
--
-- mpv's `filename` and `path` are the address it was told to load, query
-- included, and its own pages print them (the stats page's "File:" line,
-- the classic bar's title on a right-click). A transcode's address carries
-- the access token in its query. So the backend loads the address WITHOUT
-- the token, and this hook gives mpv the real one to open: `path` and
-- `filename` keep the name, only `stream-open-filename` holds the address.

local real_of = {}
local order = {}
local KEPT = 8      -- mpv's playlist holds one item; a reopen needs its own

-- Before ytdl_hook's on_load (priority 10): it reads the address we set.
mp.add_hook("on_load", 9, function()
    local real = real_of[mp.get_property("stream-open-filename", "")]
    if real then
        mp.set_property("stream-open-filename", real)
    end
end)

-- open-name <id> <name> <address>: remembered, then acknowledged. The
-- backend loads the name only after it has read its id back, so a load
-- never runs ahead of this script.
mp.register_script_message("open-name", function(id, name, real)
    if not (id and name and real) then
        return
    end
    if real_of[name] == nil then
        order[#order + 1] = name
        if #order > KEPT then
            real_of[table.remove(order, 1)] = nil
        end
    end
    real_of[name] = real
    mp.set_property("user-data/fluentfin/open-name", id)
end)
