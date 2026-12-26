// Zwischenstelle fürs Feedback aus Clippy (Cloudflare Worker).
// Clippy schickt hierhin, und erst hier kommt der geheime Webhook-Link dazu. Er steht nur bei Cloudflare als
// Secret „WEBHOOK“: nie in diese Datei, ins Repo, in Antworten oder in Logs schreiben.
// Einrichten: siehe README.md daneben. Die Datei hat absichtlich keine Abhängigkeiten, damit man sie im Dashboard
// einfach einfügen kann.

const KINDS = {
  wunsch: { title: "Wunsch", color: 0xf0b27e },
  fehler: { title: "Fehler", color: 0xff8f8f },
  lob: { title: "Lob", color: 0x8fd6b4 },
};

const MAX_BODY = 6 * 1024 * 1024;
const MAX_TEXT = 1500;
const MAX_NAME = 40;
const MAX_INFO = 200;
const MAX_IMAGES = 3;
const MAX_IMAGE = 2 * 1024 * 1024;
const MAX_LOG = 128 * 1024;

// Schutz gegen Spam. Gezählt wird in der D1-Datenbank „DB“, also für alle Cloudflare-Standorte gemeinsam.
// Ohne Datenbank geht nichts raus: lieber kein Feedback als ein zugemüllter Channel.
const MINUTE = 60_000;
const DAY = 24 * 60 * MINUTE;
const PERSON_SHORT = { count: 3, ms: 10 * MINUTE };
const PERSON_DAY = { count: 10, ms: DAY };
const ALL_SHORT = { count: 30, ms: 60 * MINUTE };
const ALL_DAY = { count: 100, ms: DAY };
const MAX_WAIT_SECONDS = 5;

const WEBHOOK_PATTERN = /^https:\/\/(?:(?:canary|ptb)\.)?discord(?:app)?\.com\/api\/(?:v\d+\/)?webhooks\/\d+\/[\w-]+$/;

function createWorker({ send = (url, init) => fetch(url, init), now = () => Date.now(), wait = sleep } = {}) {
  /** Trägt die Nachricht ein und gibt die Nummer des Eintrags zurück, null = zu viele. Prüfen und Eintragen ist ein einziger Befehl, gleichzeitige Anfragen kommen also nicht zusammen durch. */
  async function reserve(db, person) {
    const time = now();
    const results = await db.batch([
      db.prepare("CREATE TABLE IF NOT EXISTS gesendet (wer TEXT NOT NULL, zeit INTEGER NOT NULL)"),
      db.prepare("DELETE FROM gesendet WHERE zeit <= ?").bind(time - DAY),
      db
        .prepare(
          `INSERT INTO gesendet (wer, zeit) SELECT ?, ?
           WHERE (SELECT COUNT(*) FROM gesendet WHERE wer = ? AND zeit > ?) < ?
             AND (SELECT COUNT(*) FROM gesendet WHERE wer = ? AND zeit > ?) < ?
             AND (SELECT COUNT(*) FROM gesendet WHERE zeit > ?) < ?
             AND (SELECT COUNT(*) FROM gesendet WHERE zeit > ?) < ?`,
        )
        .bind(
          ...[person, time],
          ...[person, time - PERSON_SHORT.ms, PERSON_SHORT.count],
          ...[person, time - PERSON_DAY.ms, PERSON_DAY.count],
          ...[time - ALL_SHORT.ms, ALL_SHORT.count],
          ...[time - ALL_DAY.ms, ALL_DAY.count],
        ),
    ]);
    const { changes, last_row_id: id } = results[2].meta;
    return changes === 1 ? id : null;
  }

  /** Sicher nicht angekommen: zählt nicht mit, sonst wären alle gesperrt, sobald Discord klemmt. */
  async function release(db, id) {
    try {
      await db.prepare("DELETE FROM gesendet WHERE rowid = ?").bind(id).run();
    } catch {
      // Dann zählt sie eben mit
    }
  }

  async function handle(request, env) {
    const webhook = String(env?.WEBHOOK ?? "").trim();
    const ready = WEBHOOK_PATTERN.test(webhook);

    // Zum Nachschauen im Browser. Verrät nur, ob alles eingetragen ist.
    if (request.method === "GET") {
      const text = !webhook
        ? "Clippy-Feedback läuft, aber das Secret WEBHOOK fehlt noch."
        : !ready
          ? "Clippy-Feedback läuft, aber der eingetragene Link ist kein Discord-Webhook."
          : !(await works(env.DB))
            ? "Clippy-Feedback läuft, aber die Datenbank DB für den Spam-Schutz fehlt noch."
            : "Clippy-Feedback ist eingerichtet, der Spam-Schutz ist an.";
      return new Response(text, { headers: { "content-type": "text/plain; charset=utf-8", "cache-control": "no-store" } });
    }

    if (request.method !== "POST") return answer(405, "methode");

    // Eigener Kopf: Fremde Internetseiten können ihn nicht heimlich über den Browser ihrer Besucher mitschicken.
    if (request.headers.get("x-clippy") !== "1") return answer(403, "nicht-clippy");
    if (!ready || !env.DB) return answer(503, "nicht-eingerichtet");

    const length = Number(request.headers.get("content-length"));
    if (!Number.isInteger(length) || length <= 0) return answer(411, "groesse-fehlt");
    if (length > MAX_BODY) return answer(413, "zu-gross");

    let form;
    try {
      form = await request.formData();
    } catch {
      return answer(400, "kaputt");
    }

    const message = await readMessage(form);
    if (typeof message === "string") return answer(message === "zu-gross" ? 413 : 400, message);

    // Erst hier zählen: Sonst könnte einer mit kaputten Anfragen alle anderen aussperren
    let id;
    try {
      id = await reserve(env.DB, await anonymous(connection(request), webhook));
    } catch {
      return answer(503, "spam-schutz");
    }

    if (id === null) return answer(429, "zu-viele");
    const result = await deliver(webhook, message);
    // Nicht bei 502: Da kann sie trotzdem angekommen sein
    if (result.status === 429 || result.status === 503) await release(env.DB, id);
    return result;
  }

  async function deliver(webhook, message) {
    for (let attempt = 0; ; attempt++) {
      let response;
      try {
        response = await send(webhook + "?wait=true", {
          method: "POST",
          headers: { "user-agent": "DiscordBot (https://github.com/KevOnFire/clip-manager, 1.0)" },
          body: toDiscord(message),
          redirect: "manual",
        });
      } catch {
        // Den Fehler nicht ausgeben: Darin könnte der Link stehen.
        return answer(502, "discord");
      }

      if (response.ok) return answer(200);
      if (response.status === 429) {
        // Cloudflare-Adressen teilen sich viele, deshalb bremst Discord hier schneller als sonst.
        const seconds = await retryAfter(response);
        if (attempt < 2 && seconds <= MAX_WAIT_SECONDS) {
          await wait(seconds * 1000 + 200);
          continue;
        }

        return answer(429, "zu-viele");
      }

      // Webhook in Discord gelöscht oder Link falsch
      return [401, 403, 404].includes(response.status) ? answer(503, "nicht-eingerichtet") : answer(502, "discord");
    }
  }

  return { fetch: handle };
}

/** Prüft alles selbst nach, denn schicken kann hier jeder etwas. Ergebnis ist die Nachricht oder ein Fehlerkürzel. */
async function readMessage(form) {
  const kind = field(form, "art");
  const text = field(form, "text");
  if (!Object.hasOwn(KINDS, kind)) return "art";
  if (!text) return "leer";
  if (text.length > MAX_TEXT) return "zu-lang";

  const images = form.getAll("bild");
  if (images.length > MAX_IMAGES) return "zu-viele-bilder";
  for (const image of images) {
    if (typeof image === "string") return "kein-bild";
    if (image.size > MAX_IMAGE) return "zu-gross";
    const start = new Uint8Array(await image.slice(0, 3).arrayBuffer());
    if (start[0] !== 0xff || start[1] !== 0xd8 || start[2] !== 0xff) return "kein-bild";
  }

  const log = field(form, "log");
  if (log.length > MAX_LOG) return "zu-gross";
  return { kind, text, name: oneLine(field(form, "name"), MAX_NAME), info: oneLine(field(form, "pc"), MAX_INFO), images, log };
}

function toDiscord({ kind, text, name, info, images, log }) {
  const { title, color } = KINDS[kind];
  const body = new FormData();
  body.append(
    "payload_json",
    JSON.stringify({
      username: "Clippy Feedback",
      // @everyone und andere Erwähnungen lösen nichts aus
      allowed_mentions: { parse: [] },
      embeds: [{ title, color, description: plain(text), footer: { text: [name || "ohne Namen", info].filter(Boolean).join(" · ") } }],
    }),
  );
  let index = 0;
  for (const image of images) {
    body.append(`files[${index}]`, new Blob([image], { type: "image/jpeg" }), `bild-${++index}.jpg`);
  }

  if (log) body.append(`files[${index}]`, new Blob([log], { type: "text/plain" }), "fehler-log.txt");
  return body;
}

/** Eckige Klammern (und den Backslash davor) entschärfen: Sonst könnte jemand einen Link hinter harmlosem Text verstecken. */
function plain(text) {
  return text.replace(/[\\[\]]/g, "\\$&");
}

function field(form, name) {
  const value = form.get(name);
  return typeof value === "string" ? value.trim() : "";
}

function oneLine(text, max) {
  return Array.from(text.replace(/[\s\p{Cc}]+/gu, " ").trim()).slice(0, max).join("");
}

/** Internet-Anschluss. Bei IPv6 zählt nur das Netz (/56), denn jeder Anschluss hat davon Unmengen Adressen. */
function connection(request) {
  const ip = request.headers.get("cf-connecting-ip") ?? "unbekannt";
  if (!ip.includes(":")) return ip;
  const [start, end] = ip.split("::");
  const blocks = start ? start.split(":") : [];
  if (end !== undefined) {
    const rest = end ? end.split(":").length : 0;
    while (blocks.length + rest < 8) blocks.push("0");
  }

  const numbers = blocks.slice(0, 4).map((block) => parseInt(block, 16));
  numbers[3] &= 0xff00;
  return numbers.map((number) => number.toString(16)).join(":");
}

/** Adressen werden nie gespeichert, nur ein Kürzel, das sich ohne den geheimen Link nicht zurückrechnen lässt. */
async function anonymous(text, secret) {
  const utf8 = new TextEncoder();
  const key = await crypto.subtle.importKey("raw", utf8.encode(secret), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  const bytes = new Uint8Array(await crypto.subtle.sign("HMAC", key, utf8.encode(text)));
  return Array.from(bytes.slice(0, 16), (byte) => byte.toString(16).padStart(2, "0")).join("");
}

async function works(db) {
  try {
    await db.prepare("SELECT 1").first();
    return true;
  } catch {
    return false;
  }
}

async function retryAfter(response) {
  let seconds;
  try {
    seconds = (await response.json()).retry_after;
  } catch {
    seconds = undefined;
  }

  seconds = Number(seconds ?? response.headers.get("retry-after") ?? 2);
  return Number.isFinite(seconds) && seconds >= 0 ? seconds : 2;
}

function answer(status, error) {
  return Response.json(error ? { ok: false, fehler: error } : { ok: true }, { status, headers: { "cache-control": "no-store" } });
}

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

// Nur „fetch“ rausgeben: An einer zusätzlichen Eigenschaft ist das Deployen bei Cloudflare vermutlich gescheitert (26.12.2026)
export default createWorker();
