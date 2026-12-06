-- Bakes PyTaikoGreen's boss interceptions (Scripts/game/enso_intercepts.lua) into data the game
-- plays back without Lua: every pattern is drawn frame by frame into a recorder, and what it drew
-- is written out.
--
--   lua Documentation/bake-enso-intercepts.lua SKIN/Scripts/game/enso_intercepts.lua OUT_DIR
--
-- Writes OUT_DIR/intercept_STAGE.json for each boss stage:
--   { "keys": [picture names],
--     "normal": MODE, "gogo": MODE (or the string "normal" where the boss has one set for both),
--     "always": PATTERN (drawn the whole fight, looping), where the boss has one }
--   MODE    = { "fade": frames a pattern takes to leave, "events": [[frame, pattern number or 0], ...],
--               "sounds": [[names played with event 1], ...], "patterns": [PATTERN, ...] }
--   PATTERN = { "len": frames, "cues": [[frame, sound], ...],
--               "frames": [[ [key, x, y, sx, sy, rot, fade, ax, ay, add], ... ], ...] }
-- Positions are the skin's 1280x720 pixels, frames its 60 a second. A pattern's fade multiplies
-- every picture's, so the patterns are baked at 1.
local source, out_dir = arg[1], arg[2]
if not source or not out_dir then error("usage: lua bake-enso-intercepts.lua enso_intercepts.lua OUT_DIR") end
local intercepts = dofile(source)

local function number(v, places)
    local text = string.format("%." .. places .. "f", v)
    if text:find("%.") then text = text:gsub("0+$", ""):gsub("%.$", "") end
    return text == "-0" and "0" or text
end

local keys, key_index

local function bake(pattern)
    local frames, cues, cued = {}, {}, {}
    local frame
    local recorder = {}
    function recorder:spr(key, x, y, t)
        t = t or {}
        local fade = t.fade or 1
        if fade <= 0 then return end
        if not key_index[key] then
            keys[#keys + 1] = key
            key_index[key] = #keys - 1
        end
        local sx, sy = t.sx or t.s or 1, t.sy or t.s or 1
        if t.frame and t.frame ~= 0 then error(key .. " draws a cel other than the first") end
        frame[#frame + 1] = "[" .. table.concat({
            key_index[key], number(x, 2), number(y, 2), number(sx, 4), number(sy, 4), number(t.rot or 0, 2),
            number(math.min(fade, 1), 4), number(t.ax or 0.5, 2), number(t.ay or 0.5, 2), t.add and 1 or 0,
        }, ",") .. "]"
    end
    function recorder:cue_once(key, name)
        if cued[key] then return end
        cued[key] = true
        cues[#cues + 1] = string.format('[%d,"%s"]', #frames, name)
    end
    for f = 0, math.ceil(pattern.len) - 1 do
        frame = {}
        pattern.draw(recorder, f, 1)
        frames[#frames + 1] = "[" .. table.concat(frame, ",") .. "]"
    end
    return string.format('{"len":%s,"cues":[%s],"frames":[\n%s]}', number(pattern.len, 2), table.concat(cues, ","),
        table.concat(frames, ",\n"))
end

local function mode(def)
    local events, sounds, patterns = {}, {}, {}
    for i, ev in ipairs(def.events) do
        events[i] = string.format("[%s,%d]", number(ev[1], 2), ev[2])
        local names = {}
        for j, name in ipairs(def.sounds[i] or {}) do names[j] = '"' .. name .. '"' end
        sounds[i] = "[" .. table.concat(names, ",") .. "]"
    end
    for i, pattern in ipairs(def.pats) do patterns[i] = bake(pattern) end
    return string.format('{"fade":%s,"events":[%s],"sounds":[%s],"patterns":[\n%s]}', number(def.fade, 2),
        table.concat(events, ","), table.concat(sounds, ","), table.concat(patterns, ",\n"))
end

for stage, def in pairs(intercepts) do
    keys, key_index = {}, {}
    local parts = { '"normal":' .. mode(def.normal) }
    parts[#parts + 1] = '"gogo":' .. (rawequal(def.gogo, def.normal) and '"normal"' or mode(def.gogo))
    if def.always then parts[#parts + 1] = '"always":' .. bake(def.always) end
    local names = {}
    for i, key in ipairs(keys) do names[i] = '"' .. key .. '"' end
    local file = assert(io.open(string.format("%s/intercept_%d.json", out_dir, stage), "w"))
    file:write('{"keys":[', table.concat(names, ","), "],\n", table.concat(parts, ",\n"), "}\n")
    file:close()
end
