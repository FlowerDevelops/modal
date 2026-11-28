// Crash Diary: a module that comes with Modal (module API 3).
// A game stopped from Modal doesn't count as a crash: only what Modal itself calls one does.

const ui = modal.ui;
const WEEK_MS = 7 * 86400000;
const QUICK_MINUTES = 2;

const stored = modal.storage ? modal.storage.get("state") : null;
let S = { instances: stored?.instances ?? {}, log: stored?.log ?? [] };
const save = () => { if (modal.storage) modal.storage.set("state", S); };

function formatTime(minutes) {
  const whole = Math.floor(minutes);
  const h = Math.floor(whole / 60);
  const m = whole % 60;
  return h === 0 ? `${m} min` : m === 0 ? `${h} h` : `${h} h ${m} min`;
}

const when = (time) => {
  const d = new Date(time);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")} ${String(d.getHours()).padStart(2, "0")}:${String(d.getMinutes()).padStart(2, "0")}`;
};

const recentCrashes = () => S.log.filter((c) => Date.now() - c.time < WEEK_MS);
const reliability = (i) => (i.games === 0 ? 1 : 1 - i.crashes / i.games);

// What the pattern of its crashes usually means
function advice(i) {
  if (i.quick >= 2 && i.quick === i.run) {
    return "It's crashing right as it starts. That usually means a mod that doesn't fit this Minecraft version or loader, two mods that clash, or the wrong Java. Check what changed last.";
  }
  return "It's crashing after it's been running a while. That's often too little memory, or one mod misbehaving in a certain world. Its Logs tab in Modal shows the last thing it did.";
}

if (modal.permissions.includes("events")) modal.on("gameStopped", (game) => {
  if (game.test) {
    modal.log(`Test event: ${game.instance} would count as ${game.crashed ? "a crash" : "a good game"}`);
    return;
  }
  const name = String(game.instance ?? "Unknown").slice(0, 80);
  const minutes = Math.max(0, Number(game.minutes) || 0);
  const i = S.instances[name] ?? { games: 0, crashes: 0, run: 0, quick: 0, sinceCrash: 0, minutes: 0, alerted: false };
  S.instances[name] = i;
  i.games += 1;
  i.minutes += minutes;

  if (game.crashed) {
    i.crashes += 1;
    i.run += 1;
    i.quick = minutes < QUICK_MINUTES ? i.quick + 1 : 0;
    i.sinceCrash = 0;
    S.log.unshift({ time: Date.now(), instance: name, version: String(game.version ?? ""), loader: String(game.loader ?? ""), minutes });
    S.log = S.log.slice(0, 60);
    modal.log(`${name} crashed after ${formatTime(minutes)} (${i.run} in a row)`);
    alert(name, i);
    findCause(S.log[0]);
  } else {
    i.run = 0;
    i.quick = 0;
    i.sinceCrash += 1;
    if (i.alerted && i.sinceCrash >= (parseInt(modal.options.stableAfter, 10) || 5)) {
      i.alerted = false;
      if (modal.options.stableNote && modal.notify) modal.notify(`${name} looks stable again`, `${i.sinceCrash} games without a crash.`);
    }
  }
  save();
  draw();
});

// ------------------------------------------------------------ why it crashed (if it may read logs)

const idOf = (name) => (modal.instances?.list ? modal.instances.list().find((i) => i.name === name)?.id ?? null : null);
const quietly = (promise) => { promise?.catch?.((e) => modal.log(e.message)); };

// The crash report's description, and what it blames: Fabric and Forge both name suspects
function readCause(report) {
  const description = /^Description:\s*(.+)$/m.exec(report)?.[1]?.trim();
  const error = /^(?:Caused by: )?([\w.$]+(?:Exception|Error)\b[^\n]*)$/m.exec(report)?.[1]?.trim();
  const suspects = /Suspected Mods?:\s*([^\n]+)/i.exec(report)?.[1]?.trim();
  const mixin = /mixin\.[\w.]*\s+from mod\s+([\w-]+)/i.exec(report)?.[1];
  return {
    what: String(description ?? "").slice(0, 120),
    error: String(error ?? "").slice(0, 200),
    suspect: String(suspects && suspects !== "NONE" ? suspects : mixin ?? "").slice(0, 120),
  };
}

async function findCause(entry) {
  if (!modal.logs) return;
  const id = idOf(entry.instance);
  if (!id) return;
  try {
    const logs = await modal.logs.list(id);
    const report = logs.find((l) => l.name.startsWith("crash-reports/") && Date.now() - new Date(l.modified).getTime() < 10 * 60000);
    if (!report) return;
    entry.report = report.name;
    entry.cause = readCause((await modal.logs.read(id, report.name)).text);
    save();
    draw();
  } catch (e) {
    modal.log(`Couldn't read its crash report: ${e.message}`);
  }
}

function causeText(c) {
  if (!c) return null;
  const parts = [];
  if (c.suspect) parts.push(`It points to ${c.suspect}.`);
  if (c.what) parts.push(`${c.what}.`);
  if (c.error) parts.push(c.error);
  return parts.length > 0 ? parts.join(" ") : null;
}

// Its mods updated, one by one, for the case where the fix is already out
async function updateMods(name) {
  const id = idOf(name);
  if (!id || !modal.instances?.installed) return;
  try {
    const mods = (await modal.instances.installed(id)).filter((m) => m.type === "Mod").slice(0, 25);
    let updated = 0;
    for (const mod of mods) {
      const result = await modal.instances.updateMod(id, mod.project);
      if (result.updated) updated++;
    }
    if (modal.notify) modal.notify(updated === 0 ? `${name}'s mods are up to date` : `Updated ${updated} ${updated === 1 ? "mod" : "mods"} in ${name}`, "See if it still crashes.");
  } catch (e) {
    if (modal.notify) modal.notify(`Couldn't update ${name}'s mods`, e.message);
  }
}

// Modal asks first, in its own window
async function deleteInstance(name) {
  const id = idOf(name);
  if (!id || !modal.instances?.delete) return;
  try {
    const result = await modal.instances.delete(id);
    if (result.deleted) {
      delete S.instances[name];
      save();
      draw();
    }
  } catch (e) {
    if (modal.notify) modal.notify(`Couldn't delete ${name}`, e.message);
  }
}

// What servers' consoles have said lately that looks wrong
let serverNotes = [];
async function checkServers() {
  if (!modal.servers) return;
  try {
    const notes = [];
    for (const server of (await modal.servers.list()).slice(0, 10)) {
      const lines = await modal.servers.console(server.id);
      const bad = lines.filter((l) => /\b(ERROR|FATAL|SEVERE)\b|Exception|Can't keep up/.test(l));
      notes.push({ name: server.name, version: server.version, count: bad.length, last: String(bad[bad.length - 1] ?? "").slice(0, 200) });
    }
    serverNotes = notes;
    if (modal.sidebar) modal.sidebar.refresh();
  } catch (e) {
    modal.log(`Couldn't read the servers: ${e.message}`);
  }
}

function showLabel() {
  if (!modal.sidebarEdit) return;
  const count = recentCrashes().length;
  quietly(modal.sidebarEdit.label("self", count > 0 ? `Crash Diary (${count})` : null));
}

function alert(name, i) {
  const needed = parseInt(modal.options.alertAfter, 10) || 2;
  if (i.run < needed) return;
  i.alerted = true;
  // Once it's alerted, again only as the run grows by as many again
  if ((i.run - needed) % needed !== 0) return;
  const title = i.run === 1 ? `${name} crashed` : `${name} has crashed ${i.run} times in a row`;
  if (modal.options.alertKind === "A pop-up" && modal.popup) {
    modal.popup({ title, text: advice(i), buttons: [{ text: "OK", style: "primary" }] });
  } else if (modal.options.alertKind !== "Nothing" && modal.notify) {
    modal.notify(title, "Crash Diary has more about it.");
  }
}

function showCard() {
  if (!modal.home) return;
  const recent = recentCrashes();
  const mode = modal.options.card;
  if (mode === "Never" || (mode !== "Always" && recent.length === 0)) {
    modal.home.clear();
    return;
  }
  const worst = Object.entries(S.instances).filter(([, i]) => i.run > 0).sort((a, b) => b[1].run - a[1].run)[0];
  modal.home.card({
    title: recent.length === 0 ? "No crashes this week" : recent.length === 1 ? "1 crash this week" : `${recent.length} crashes this week`,
    text: worst ? `${worst[0]}: ${worst[1].run} in a row.` : recent.length > 0 ? `Latest: ${recent[0].instance}.` : "Everything's running well.",
    icon: "bug",
  });
}

function instanceItem([name, i]) {
  const buttons = [];
  if (idOf(name)) {
    if (i.run > 0 && modal.instances?.updateMod) buttons.push(ui.button("Update its mods", () => updateMods(name), "ghost"));
    if (i.run > 0 && modal.instances?.delete) buttons.push(ui.button("Delete", () => deleteInstance(name), "ghost"));
  }
  const badges = [];
  if (i.run > 0) badges.push(`${i.run} in a row`);
  else if (i.crashes > 0) badges.push(`${i.sinceCrash} good since`);
  const share = reliability(i);
  return ui.item(
    {
      title: name,
      text: `${i.crashes} of ${i.games} ${i.games === 1 ? "game" : "games"} crashed, ${formatTime(i.minutes)} played.`,
      aside: `${Math.round(share * 100)}%`,
      icon: i.run > 0 ? "bug" : "shield-check",
      color: i.run > 0 ? "danger" : "success",
      badges,
    },
    ...(i.run > 0 ? [ui.text(advice(i), "caption")] : []),
    ui.progress(share, undefined, i.run > 0 ? { color: "danger" } : { color: "success" }),
    ...buttons,
  );
}

function crashItem(c) {
  const cause = causeText(c.cause);
  return ui.item({
    title: c.instance,
    text: cause ?? `After ${formatTime(c.minutes)}.`,
    aside: when(c.time),
    icon: "bug",
    color: "danger",
    badges: [c.version, c.loader, ...(cause ? [`After ${formatTime(c.minutes)}`] : [])].filter((b) => b.length > 0),
  });
}

function askToClear() {
  const clear = () => {
    S = { instances: {}, log: [] };
    if (modal.storage) modal.storage.remove("state");
    draw();
  };
  if (!modal.popup) return clear();
  modal.popup({
    title: "Clear the diary?",
    text: "This forgets every crash and game it has counted.",
    buttons: [{ text: "Keep it" }, { text: "Clear it", style: "primary", onPress: clear }],
  });
}

function page() {
  const instances = Object.entries(S.instances).sort((a, b) => b[1].run - a[1].run || reliability(a[1]) - reliability(b[1]));
  const games = instances.reduce((sum, [, i]) => sum + i.games, 0);
  const crashes = instances.reduce((sum, [, i]) => sum + i.crashes, 0);
  const share = games === 0 ? 1 : 1 - crashes / games;
  const recent = recentCrashes().length;
  const worst = instances.find(([, i]) => i.run > 0);
  return ui.column(
    ui.hero(
      {
        title: crashes === 0 ? "No crashes so far" : `${crashes} ${crashes === 1 ? "crash" : "crashes"} in ${games} games`,
        subtitle: games === 0 ? "It fills in as you play." : `${recent} in the last 7 days.`,
      },
      ui.ring(share, `${Math.round(share * 100)}%`, { subtitle: "reliable", color: share < 0.7 ? "danger" : share < 0.9 ? "warning" : "success" }),
    ),
    ...(worst ? [ui.notice(advice(worst[1]), { title: `${worst[0]} keeps crashing`, color: "warning" })] : []),
    ...(instances.length > 0
      ? [ui.section("By instance", {}, ui.rows(...instances.slice(0, 30).map(instanceItem)))]
      : [ui.empty("Nothing yet", "Play a game: each instance's record shows here.", "shield-check")]),
    ...(modal.servers ? [ui.section("Your servers", { subtitle: "What their consoles have said lately." },
      serverNotes.length > 0
        ? ui.rows(...serverNotes.map((n) => ui.item({
          title: n.name,
          text: n.count > 0 ? n.last : "No errors in what's there now.",
          aside: n.count > 0 ? `${n.count} ${n.count === 1 ? "error" : "errors"}` : undefined,
          icon: n.count > 0 ? "triangle-alert" : "shield-check",
          color: n.count > 0 ? "warning" : "success",
        })))
        : ui.text("No servers to look at.", "caption"),
      ui.row(ui.button("Check again", checkServers, "ghost")))] : []),
    ...(S.log.length > 0 ? [
      ui.section("Latest crashes", { aside: `${S.log.length}` }, ui.rows(...S.log.slice(0, 20).map(crashItem))),
      ui.divider(),
      ui.row(ui.button("Clear the diary", askToClear, "ghost")),
    ] : []),
  );
}

function draw() {
  showCard();
  showLabel();
  if (modal.sidebar) modal.sidebar.refresh();
}

if (modal.sidebar) modal.sidebar.render(page);
showCard();
showLabel();
checkServers();