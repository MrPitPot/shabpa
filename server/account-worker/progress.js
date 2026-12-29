// Explicit allowlist mirrored by RewardsCloudProgress.cs. Keep both in sync when the catalog changes.
// NO wallet, purchases, bot handles, birthday, game names, play-time or usage history.
const MEDALS = new Set(["hello", "tour", "curious", "explorer", "tinker", "firstgame", "gamenight", "allrounder", "marathon", "fiftyhours", "realowl", "firsttick", "doer", "focus", "calm", "broom", "housekeeper", "ontime", "nightdl", "teacher", "careful", "overlay", "friend", "sevennights", "companion", "hundred", "midnight", "pumpkin", "collector", "dnsvisit", "healthvisit", "weathervisit", "micvisit", "playtimevisit", "colourful", "backups3", "morningcall", "telegram", "showoff", "streak7", "streak30", "streak100", "streak365", "lvl10", "lvl25", "lvl50", "lvl75", "lvl100", "quests10", "quests50", "quests200", "quests1000", "sessions10", "sessions100", "chat25", "chat200", "chat1000", "marathon6", "games15", "earlybird", "nowruz", "yalda", "gamer100", "gamer500", "hours200", "hours500", "hours2000", "tasks100", "tasks500", "tasks2000", "focus50", "focus200", "focus1000", "ram100", "ram500", "days200", "days365", "days1000", "coll30", "coll45", "allmedals"]);
const CLAIMS = new Set(["d.game", "d.game2", "d.focus", "d.focus2", "d.task", "d.task3", "d.ram", "d.power", "d.explore", "d.chat", "d.net", "d.night", "w.days", "w.focus3", "w.chat", "w.focus", "w.task", "w.game6", "w.game12", "w.focus10", "w.streak", "o.profile", "o.tour", "o.birthday", "o.theme", "o.backup", "o.download", "o.bot", "o.power", "o.wake", "o.overlay", "o.game", "o.focus", "o.task", "o.ram", "o.ping", "o.dns", "o.health", "o.mic", "o.weather", "o.launcher", "o.chat", "o.share", "o.days3", "o.wardrobe", "o.firstbuy", "o.gamehistory", "o.twogames", "o.connectioncheck", "o.shadercheck", "o.framecheck", "o.backupverify"]);
const MAX_CLAIMS = 1200, MAX_XP = 10_000_000, MAX_STREAK = 10000;
const FIELDS = ["earnedXp", "bestStreak", "tourDone", "tourOffered", "medals", "claims"];
const isObject = x => x !== null && typeof x === "object" && !Array.isArray(x);
const exact = (x, keys) => isObject(x) && Object.keys(x).length === keys.length && keys.every(k => Object.hasOwn(x, k));
const int = (n, max) => Number.isInteger(n) && n >= 0 && n <= max;

function validDay(s, compact = false) {
  if (typeof s !== "string" || !(compact ? /^\d{8}$/ : /^\d{4}-\d{2}-\d{2}$/).test(s)) return false;
  const iso = compact ? s.slice(0,4) + "-" + s.slice(4,6) + "-" + s.slice(6,8) : s;
  const y = Number(iso.slice(0,4));
  if (y < 2000 || y > 2200) return false;
  const d = new Date(iso + "T00:00:00Z");
  return Number.isFinite(d.valueOf()) && d.toISOString().slice(0,10) === iso;
}
function claimOk(s) {
  if (s === "gift-5k") return true;
  if (typeof s !== "string") return false;
  const [id, date, extra] = s.split(":");
  if (extra !== undefined) return false;
  if (date === undefined) return id.startsWith("o.") && CLAIMS.has(id);
  if (id === "streak") return validDay(date);
  return (id === "bonus.d" || id === "bonus.w" || CLAIMS.has(id) && (id.startsWith("d.") || id.startsWith("w.")))
      && validDay(date, true);
}
function limitClaims(xs) {
  const clean = [...new Set(xs)];
  const permanent = clean.filter(x => !x.includes(":")).sort();
  const dated = clean.filter(x => x.includes(":")).sort((a,b) => {
    const d = x => x.split(":")[1].replaceAll("-","");
    return d(a) === d(b) ? (a < b ? -1 : a > b ? 1 : 0) : d(a) < d(b) ? 1 : -1;
  });
  return [...permanent, ...dated.slice(0, MAX_CLAIMS - permanent.length)];
}
export function validProgress(p) {
  return exact(p, FIELDS) && int(p.earnedXp, MAX_XP) && int(p.bestStreak, MAX_STREAK) &&
    typeof p.tourDone === "boolean" && typeof p.tourOffered === "boolean" && isObject(p.medals) &&
    Object.keys(p.medals).every(k => MEDALS.has(k) && validDay(p.medals[k])) &&
    Array.isArray(p.claims) && p.claims.length <= MAX_CLAIMS && p.claims.every(claimOk) &&
    new Set(p.claims).size === p.claims.length;
}
export function emptyProgress() {
  return { earnedXp: 0, bestStreak: 0, tourDone: false, tourOffered: false, medals: {}, claims: [] };
}
export function mergeProgress(a,b) {
  if (!validProgress(a) || !validProgress(b)) throw new Error("invalid progress");
  const medals = {...a.medals};
  for (const [id, day] of Object.entries(b.medals)) if (!medals[id] || medals[id] > day) medals[id] = day;
  return {
    earnedXp: Math.max(a.earnedXp,b.earnedXp), bestStreak: Math.max(a.bestStreak,b.bestStreak),
    tourDone: a.tourDone || b.tourDone, tourOffered: a.tourOffered || b.tourOffered,
    medals, claims: limitClaims([...a.claims,...b.claims]),
  };
}
// A historical v1 client blob was never server-authoritative. Preserve it separately and extract
// only recognized progression metadata; never turn local/legacy Feathers, Owned or BotTakes into money.
export function legacyProgress(blob) {
  let r;
  try { r = JSON.parse(blob); } catch { return null; }
  if (!isObject(r)) return null;
  const get = k => r[k] ?? r[k[0].toLowerCase()+k.slice(1)];
  const clean = emptyProgress();
  const xp = get("TotalFeathers"), streak = get("BestStreak");
  if (int(xp, MAX_XP)) clean.earnedXp = xp;
  if (int(streak, MAX_STREAK)) clean.bestStreak = streak;
  clean.tourDone = get("TourDone") === true; clean.tourOffered = get("TourOffered") === true;
  if (isObject(get("Medals"))) for (const [id, when] of Object.entries(get("Medals"))) {
    if (MEDALS.has(id) && typeof when === "string" && validDay(when.slice(0,10))) clean.medals[id] = when.slice(0,10);
  }
  if (Array.isArray(get("Claimed"))) clean.claims = limitClaims(get("Claimed").filter(claimOk));
  return clean;
}
export const validProgressPut = body => exact(body, ["schema", "rev", "progress"]) &&
   body.schema === 2 && int(body.rev, 2147483646) && validProgress(body.progress);

// D1 provides an atomic conditional update. KV's eventual consistency cannot protect concurrent writers.
async function row(env, uid) {
  return await env.PROGRESS.prepare("SELECT rev, blob FROM progress_v2 WHERE uid = ?").bind(uid).first();
}
export async function readProgress(env, uid) {
  const existing = await row(env, uid);
  const legacy = await env.ACCOUNTS.get("save:" + uid, "json");
  if (existing) {
    const progress = JSON.parse(existing.blob);
    if (!Number.isInteger(existing.rev) || existing.rev < 1 || !validProgress(progress)) throw new Error("invalid stored v2 progress");
    return { rev: existing.rev, progress, legacyBackup: !!legacy };
  }
  if (legacy) {
    const progress = legacyProgress(legacy.blob);
    if (!progress) throw new Error("unreadable legacy progress");
    return { rev: 0, progress, legacyBackup: true };
  }
  return { rev: 0, progress: null, legacyBackup: false };
}
export async function writeProgress(env, uid, input) {
  const current = await readProgress(env, uid);
  if (current.rev !== input.rev) return null;
  const progress = mergeProgress(current.progress || emptyProgress(), input.progress);
  const blob = JSON.stringify(progress);
  const next = input.rev + 1;
  const result = input.rev === 0
    ? await env.PROGRESS.prepare("INSERT INTO progress_v2 (uid, rev, blob) VALUES (?, ?, ?) ON CONFLICT(uid) DO NOTHING").bind(uid, next, blob).run()
    : await env.PROGRESS.prepare("UPDATE progress_v2 SET rev = ?, blob = ? WHERE uid = ? AND rev = ?").bind(next, blob, uid, input.rev).run();
  return result.meta.changes === 1 ? next : null;
}
