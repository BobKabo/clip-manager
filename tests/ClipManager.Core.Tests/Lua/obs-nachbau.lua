-- Nachbau von OBS und den Windows-Funktionen, damit obs/spiel-erfassung.lua ohne beides läuft (ToastEdgeTests.cs).
-- Aufruf: luajit obs-nachbau.lua <Skript> <Ablauf>
-- Der Ablauf darf benutzen: captures, files, locked, mini, mics, recording, now, settings, timers, pid, window_title, save(pfad), seconds(n) und watch(n).
-- Ausgabe: eine Zeile pro Ergebnis, Art + Inhalt als Hex (signal, move, file, status).

local ffi = require("ffi")

captures = {}          -- Spielaufnahme-Quellen: { hooked, audio, exe, title }
mics = {}              -- Mikros: { name, level, on (Spur mit Ton, ab 0), mixers, muted, off, pending, ptt }
recording = true       -- Replaypuffer läuft
files = {}             -- vorhandene Dateien
locked = false         -- Umbenennen schlägt fehl
mini = true            -- ClippyMini.exe läuft
now = 1800000000
clock = 1000           -- Sekunden seit dem Start von Windows
pid = 100              -- Prozessnummer des Spiels, 0 = Fenster nicht zu finden
window_title = nil     -- Titel des Spielfensters, wenn er sich seit dem Einhaken geändert hat
timers = {}
settings = { text_source = "", warn_list = "ClipManager.exe", warn_sound = false, rename_clips = true }

local replay, on_event = nil, nil
local disk = {}        -- Statusdatei

local function emit(kind, text)
    print(kind .. " " .. (text:gsub(".", function(c) return string.format("%02X", c:byte()) end)))
end

-- ---------- Windows ----------

local function narrow(buf)
    local bytes, i = {}, 0
    while buf[i] ~= 0 do
        bytes[#bytes + 1] = string.char(tonumber(buf[i]))
        i = i + 1
    end
    return table.concat(bytes)
end

local user32 = {
    FindWindowW = function(class, title)
        if class ~= nil and narrow(class) == "ClippyEytMini" then return ffi.cast("void*", mini and 1 or 0) end
        return ffi.cast("void*", pid ~= 0 and (window_title == nil or window_title == narrow(title)) and 2 or 0)
    end,
    GetWindowThreadProcessId = function(_, out)
        out[0] = pid
        return 1
    end,
    SendMessageTimeoutW = function(_, msg, _, l, _, ms)
        local data = ffi.cast("CLIPPY_COPYDATA*", l)[0]
        assert(msg == 0x4A and tonumber(data.id) == 0x434C4950 and ms <= 200)
        emit("signal", ffi.string(data.data, tonumber(data.bytes)))
        return 1
    end,
}
-- OBS füllt nur Spuren, die gerade aufgenommen werden (nachgesehen in OBS 30: process_audio_source_tick)
local silence, sound = ffi.new("float[1024]"), ffi.new("float[1024]")
local libobs = {
    obs_get_source_by_name = function(name)
        for i, m in ipairs(mics) do if m.name == name then return ffi.cast("void*", i) end end
        return nil
    end,
    obs_source_release = function() end,
    obs_source_get_audio_mix = function(source, mix)
        local m = mics[tonumber(ffi.cast("intptr_t", source))]
        if m.broken then error("gibt es nicht") end
        ffi.fill(sound, ffi.sizeof(sound))
        sound[1000] = -(m.level or 0)
        for i = 0, 47 do mix[i] = math.floor(i / 8) == (m.on or 0) and i % 8 < 2 and sound or silence end
    end,
}
ffi.load = function(name)
    return name == "user32" and user32 or name == "obs" and libobs or { PlaySoundW = function() end }
end
ffi.C = {
    -- Bytes statt UTF-16: reicht, um den Text wieder herauszubekommen
    MultiByteToWideChar = function(_, _, str, _, buf)
        if buf ~= nil then
            for i = 1, #str do buf[i - 1] = str:byte(i) end
            buf[#str] = 0
        end
        return #str + 1
    end,
    GetFileAttributesW = function(path) return files[(narrow(path):gsub("/", "\\"))] and 32 or 0xFFFFFFFF end,
    MoveFileExW = function(from, to)
        from, to = narrow(from), narrow(to)
        if locked or not files[from] or files[to] then return 0 end
        files[from], files[to] = nil, true
        emit("move", to)
        return 1
    end,
}

os.time = function() return now end
os.getenv = function() return "C:\\AppData" end
os.remove = function(path) disk[path] = nil end
os.rename = function(from, to) disk[to], disk[from] = disk[from], nil end
local open = io.open
io.open = function(path, mode)
    if path:sub(1, 10) ~= "C:\\AppData" then return open(path, mode) end
    return { write = function(_, text) disk[path] = text end, close = function() end }
end

-- ---------- OBS ----------

local function nothing() end
obslua = setmetatable({
    OBS_FRONTEND_EVENT_REPLAY_BUFFER_SAVED = 7,
    os_gettime_ns = function() return clock * 1e9 end,
    obs_enum_sources = function()
        local all = {}
        for _, c in ipairs(captures) do all[#all + 1] = c end
        for _, m in ipairs(mics) do all[#all + 1] = m end
        return all
    end,
    obs_source_get_unversioned_id = function(src) return src.name and (src.id or "wasapi_input_capture") or "game_capture" end,
    obs_source_get_name = function(src) return src.name or "Spiel" end,
    obs_source_get_audio_mixers = function(src) return src.mixers or 255 end,
    obs_source_muted = function(src) return src.muted == true end,
    obs_source_active = function(src) return not src.off end,
    obs_source_audio_pending = function(src) return src.pending == true end,
    obs_source_push_to_talk_enabled = function(src) return src.ptt == true end,
    obs_frontend_replay_buffer_active = function() return recording end,
    obs_frontend_recording_active = function() return false end,
    obs_frontend_streaming_active = function() return false end,
    obs_source_get_settings = function(src) return { capture_audio = src.audio } end,
    obs_source_get_proc_handler = function(src) return src end,
    calldata_create = function() return {} end,
    proc_handler_call = function(src, name, cd)
        if name ~= "get_hooked" then return false end
        cd.hooked, cd.title, cd.executable = src.hooked, src.title, src.exe
        return true
    end,
    calldata_bool = function(cd, key) return cd[key] end,
    calldata_string = function(cd, key) return cd[key] end,
    obs_data_get_bool = function(data, key) return data[key] end,
    obs_data_get_string = function(data, key) return data[key] end,
    obs_data_get_int = function(data, key) return data[key] end,
    obs_frontend_get_replay_buffer_output = function() return {} end,
    obs_output_get_settings = function() return { max_time_sec = 30 } end,
    obs_frontend_get_last_replay = function() return replay end,
    obs_frontend_add_event_callback = function(f) on_event = f end,
    timer_add = function(f) timers[#timers + 1] = f end,
    timer_remove = function(f)
        for i, t in ipairs(timers) do
            if t == f then table.remove(timers, i) return end
        end
    end,
}, { __index = function() return nothing end })

function save(path)
    replay = path
    if path ~= nil then files[(path:gsub("/", "\\"))] = true end
    on_event(obslua.OBS_FRONTEND_EVENT_REPLAY_BUFFER_SAVED)
end

-- n Sekunden Spiel-Prüfung
function watch(n)
    for _ = 1, n do
        clock, now = clock + 1, now + 1
        timers[1]()
    end
end

-- n Sekunden Mikro-Prüfung (step: so viel Zeit vergeht zwischen zwei Aufrufen)
function seconds(n, step)
    for _ = 1, n do
        clock = clock + (step or 1)
        timers[2]()
    end
end

dofile(arg[1])
script_update(settings)
script_load(settings)
dofile(arg[2])

for path in pairs(files) do emit("file", path) end
emit("status", disk["C:\\AppData\\Clippy-eyt\\obs-spiel.txt"] or "")
