// Milestones 3: a module that comes with Modal (module API 3).
// All it knows comes from games starting and stopping, kept in its own storage on this PC. Any permission can be
// switched off, so each part checks it's there: without storage it remembers until Modal closes, and so on.

const HOUR = 60;
const DAY_MS = 86400000;
const ui = modal.ui;

const CATEGORIES = [
  { id: "games", title: "Games played", icon: "gamepad-2" },
  { id: "time", title: "Time played", icon: "clock" },
  { id: "long", title: "Long days", icon: "flame" },
  { id: "regular", title: "Coming back", icon: "calendar" },
  { id: "clock", title: "The clock", icon: "moon" },
  { id: "variety", title: "Variety", icon: "compass" },
  { id: "crashes", title: "Crashes", icon: "bug" },
];

// Reached by a count getting to its goal ([have, need]) or by something happening once (a flag).
// big: worth a pop-up. secret: its name stays hidden until it's reached (unless the options say otherwise).
const MILESTONES = [
  { id: "first", cat: "games", name: "First steps", text: "Your first game with Milestones on.", goal: (s) => [s.sessions, 1] },
  { id: "regular", cat: "games", name: "Regular", text: "25 games played.", goal: (s) => [s.sessions, 25] },
  { id: "devoted", cat: "games", name: "Devoted", text: "100 games played.", goal: (s) => [s.sessions, 100], big: true },
  { id: "veteran", cat: "games", name: "Veteran", text: "500 games played.", goal: (s) => [s.sessions, 500], big: true },

  { id: "hour", cat: "time", name: "Settling in", text: "An hour played.", goal: (s) => [s.minutes, HOUR], time: true },
  { id: "ten", cat: "time", name: "Getting comfortable", text: "10 hours played in all.", goal: (s) => [s.minutes, 10 * HOUR], time: true },
  { id: "day", cat: "time", name: "A whole day", text: "24 hours played in all.", goal: (s) => [s.minutes, 24 * HOUR], time: true },
  { id: "hundred", cat: "time", name: "Centurion", text: "100 hours played in all.", goal: (s) => [s.minutes, 100 * HOUR], time: true, big: true },
  { id: "fivehundred", cat: "time", name: "Half a thousand", text: "500 hours played in all.", goal: (s) => [s.minutes, 500 * HOUR], time: true, big: true },
  { id: "thousand", cat: "time", name: "Four digits", text: "1,000 hours played in all.", goal: (s) => [s.minutes, 1000 * HOUR], time: true, big: true },

  { id: "marathon", cat: "long", name: "Marathon", text: "One game that lasted three hours.", goal: (s) => [s.longest, 3 * HOUR], time: true },
  { id: "ultra", cat: "long", name: "Ultramarathon", text: "One game that lasted six hours.", goal: (s) => [s.longest, 6 * HOUR], time: true, big: true },
  { id: "threeday", cat: "long", name: "Just one more", text: "Three games in one day.", goal: (s) => [s.mostGamesInDay, 3] },
  { id: "fivehours", cat: "long", name: "Day off", text: "Five hours played in one day.", goal: (s) => [s.mostMinutesInDay, 5 * HOUR], time: true },

  { id: "week", cat: "regular", name: "Seven days straight", text: "Played seven days in a row.", goal: (s) => [s.bestStreak, 7] },
  { id: "month", cat: "regular", name: "A month straight", text: "Played thirty days in a row.", goal: (s) => [s.bestStreak, 30], big: true },
  { id: "tendays", cat: "regular", name: "Ten days in", text: "Played on ten different days.", goal: (s) => [s.daysPlayed, 10] },
  { id: "hundreddays", cat: "regular", name: "A hundred days", text: "Played on a hundred different days.", goal: (s) => [s.daysPlayed, 100], big: true },
  { id: "year", cat: "regular", name: "All year round", text: "Played in twelve different months.", goal: (s) => [s.months.length, 12], big: true },
  { id: "weekend", cat: "regular", name: "Weekend warrior", text: "Played on a Saturday and the Sunday after.", flag: "weekend" },
  { id: "back", cat: "regular", name: "Welcome back", text: "Back after a month away.", flag: "back" },

  { id: "owl", cat: "clock", name: "Night owl", text: "Played past midnight.", flag: "owl" },
  { id: "bird", cat: "clock", name: "Early bird", text: "Started a game before 7 in the morning.", flag: "bird" },
  { id: "lunch", cat: "clock", name: "Lunch break", text: "A short game at noon on a weekday.", flag: "lunch", secret: true },
  { id: "newyear", cat: "clock", name: "First of the year", text: "Played on the 1st of January.", flag: "newyear", secret: true },
  { id: "halloween", cat: "clock", name: "Spooky session", text: "Played on Halloween.", flag: "halloween", secret: true },
  { id: "winter", cat: "clock", name: "Cosy by the fire", text: "Played on Christmas Day.", flag: "winter", secret: true },

  { id: "explorer", cat: "variety", name: "Explorer", text: "Three different instances played.", goal: (s) => [s.instances.length, 3] },
  { id: "collector", cat: "variety", name: "Collector", text: "Ten different instances played.", goal: (s) => [s.instances.length, 10] },
  { id: "curator", cat: "variety", name: "Curator", text: "Twenty-five different instances played.", goal: (s) => [s.instances.length, 25], big: true },
  { id: "homebody", cat: "variety", name: "Home sweet home", text: "50 hours in one instance.", goal: (s) => [topMinutes(s), 50 * HOUR], time: true },
  { id: "loaders", cat: "variety", name: "Loader hopper", text: "Played with three different loaders.", goal: (s) => [s.loaders.length, 3] },
  { id: "allloaders", cat: "variety", name: "Full set", text: "Played with all five: Vanilla, Fabric, Forge, NeoForge and Quilt.", goal: (s) => [s.loaders.length, 5], big: true },
  { id: "versions", cat: "variety", name: "Time traveller", text: "Five different Minecraft versions played.", goal: (s) => [s.versions.length, 5] },
  { id: "archivist", cat: "variety", name: "Archivist", text: "Fifteen different Minecraft versions played.", goal: (s) => [s.versions.length, 15], big: true },
  { id: "old", cat: "variety", name: "Old school", text: "Played Minecraft 1.12 or older.", flag: "old" },
  { id: "ancient", cat: "variety", name: "Ancient history", text: "Played Minecraft 1.7 or older.", flag: "ancient", secret: true },
  { id: "edge", cat: "variety", name: "Bleeding edge", text: "Played a snapshot or a pre-release.", flag: "edge" },

  { id: "recover", cat: "crashes", name: "Back on your feet", text: "Half an hour of play right after a crash.", flag: "recover" },
  { id: "steady", cat: "crashes", name: "Steady hands", text: "25 games in a row without a crash.", goal: (s) => [s.bestSteady, 25] },
  { id: "dummy", cat: "crashes", name: "Crash test dummy", text: "Ten crashes, and you kept going.", goal: (s) => [s.crashes, 10], secret: true },
];

const RANKS = [
  [0, "Newcomer"], [0.1, "Wanderer"], [0.25, "Regular"], [0.45, "Seasoned"], [0.65, "Veteran"], [0.85, "Master"], [1, "Legend"],
];

// ------------------------------------------------------------ what it remembers

const blank = (s) => ({
  sessions: s.sessions ?? 0,
  minutes: s.minutes ?? 0,
  longest: s.longest ?? 0,
  crashes: s.crashes ?? 0,
  instances: s.instances ?? [],
  loaders: s.loaders ?? [],
  versions: s.versions ?? [],
  byInstance: s.byInstance ?? {},
  dayMinutes: s.dayMinutes ?? {},
  dayGames: s.dayGames ?? {},
  months: s.months ?? [],
  daysPlayed: s.daysPlayed ?? 0,
  mostGamesInDay: s.mostGamesInDay ?? 0,
  mostMinutesInDay: s.mostMinutesInDay ?? 0,
  lastDay: s.lastDay ?? null,
  streak: s.streak ?? 0,
  bestStreak: Math.max(s.bestStreak ?? 0, s.streak ?? 0),
  steady: s.steady ?? 0,
  bestSteady: s.bestSteady ?? 0,
  saturday: s.saturday ?? null,
  crashed: s.crashed ?? false,
  flags: s.flags ?? {},
  unlocked: s.unlocked ?? {}, // milestone id -> the day it was reached
  pinned: s.pinned ?? null,
});

const stored = modal.storage ? modal.storage.get("state") : null;
let S = blank(stored ?? {});
const save = () => { if (modal.storage) modal.storage.set("state", S); };

function remember(list, value) {
  const text = String(value ?? "").slice(0, 80);
  if (text.length > 0 && !list.includes(text) && list.length < 200) list.push(text);
}

// Days in local time ("2026-11-01"), and whole days between two of them
const dayOf = (date) =>
  `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`;
const daysBetween = (a, b) => Math.round((new Date(b) - new Date(a)) / DAY_MS);
const topMinutes = (s) => Object.values(s.byInstance).reduce((a, b) => Math.max(a, b), 0);

function formatTime(minutes) {
  const whole = Math.floor(minutes);
  const h = Math.floor(whole / 60);
  const m = whole % 60;
  return h === 0 ? `${m} min` : m === 0 ? `${h} h` : `${h} h ${m} min`;
}

// The days of this week, oldest first, as the options count weeks
function thisWeek() {
  const now = new Date();
  const first = modal.options.weekStart === "Sunday" ? 0 : 1;
  const back = (now.getDay() - first + 7) % 7;
  const days = [];
  for (let i = back; i >= 0; i--) days.push(new Date(now.getFullYear(), now.getMonth(), now.getDate() - i));
  return days;
}

const weekMinutes = () => thisWeek().reduce((sum, d) => sum + (S.dayMinutes[dayOf(d)] ?? 0), 0);

// ------------------------------------------------------------ a game ends

if (modal.permissions.includes("events")) modal.on("gameStopped", (game) => {
  if (game.test) {
    modal.log(`Test event: a ${game.minutes} min game of ${game.instance} would count here`);
    return;
  }
  const minutes = Math.max(0, Number(game.minutes) || 0);
  const needed = modal.options.minimum === "5 minutes or more" ? 5 : modal.options.minimum === "1 minute or more" ? 1 : 0;
  if (minutes < needed) {
    modal.log(`${game.instance}: ${formatTime(minutes)}, too short to count`);
    return;
  }
  const end = new Date();
  const start = new Date(end.getTime() - minutes * 60000);
  const today = dayOf(end);
  const version = String(game.version ?? "");

  S.sessions += 1;
  S.minutes += minutes;
  S.longest = Math.max(S.longest, minutes);
  remember(S.instances, game.instance);
  remember(S.loaders, game.loader);
  remember(S.versions, version);
  const name = String(game.instance ?? "").slice(0, 80);
  if (name && (name in S.byInstance || Object.keys(S.byInstance).length < 100)) S.byInstance[name] = (S.byInstance[name] ?? 0) + minutes;

  // Days: how much on each (the last two months are kept), days in a row, and coming back after a long time away
  S.dayMinutes[today] = (S.dayMinutes[today] ?? 0) + minutes;
  S.dayGames[today] = (S.dayGames[today] ?? 0) + 1;
  S.mostGamesInDay = Math.max(S.mostGamesInDay, S.dayGames[today]);
  S.mostMinutesInDay = Math.max(S.mostMinutesInDay, S.dayMinutes[today]);
  for (const d of Object.keys(S.dayMinutes)) {
    if (daysBetween(d, today) > 62) {
      delete S.dayMinutes[d];
      delete S.dayGames[d];
    }
  }
  remember(S.months, today.slice(0, 7));
  if (S.lastDay !== today) {
    const gap = S.lastDay ? daysBetween(S.lastDay, today) : null;
    if (gap !== null && gap >= 30) S.flags.back = true;
    S.streak = gap === 1 ? S.streak + 1 : 1;
    S.bestStreak = Math.max(S.bestStreak, S.streak);
    S.daysPlayed += 1;
    S.lastDay = today;
  }

  // The clock
  if (dayOf(start) !== today || start.getHours() < 4) S.flags.owl = true;
  if (start.getHours() >= 4 && start.getHours() < 7) S.flags.bird = true;
  if (start.getHours() === 12 && minutes <= 60 && end.getDay() >= 1 && end.getDay() <= 5) S.flags.lunch = true;
  if (end.getMonth() === 0 && end.getDate() === 1) S.flags.newyear = true;
  if (end.getMonth() === 9 && end.getDate() === 31) S.flags.halloween = true;
  if (end.getMonth() === 11 && end.getDate() === 25) S.flags.winter = true;

  // A Saturday, then the Sunday right after it
  if (end.getDay() === 6) S.saturday = today;
  if (end.getDay() === 0 && S.saturday && daysBetween(S.saturday, today) === 1) S.flags.weekend = true;

  // Versions: an old one, or one not released yet
  const minor = /^1\.(\d+)(?:\.|$)/.exec(version);
  if (minor && Number(minor[1]) <= 12) S.flags.old = true;
  if ((minor && Number(minor[1]) <= 7) || /^[abc]\d/.test(version)) { S.flags.old = true; S.flags.ancient = true; }
  if (/\d\dw\d\d[a-z]|-pre|-rc|snapshot/i.test(version)) S.flags.edge = true;

  // Crashes, and playing on after one
  if (S.crashed && !game.crashed && minutes >= 30) S.flags.recover = true;
  S.crashed = Boolean(game.crashed);
  if (game.crashed) {
    S.crashes += 1;
    S.steady = 0;
  } else {
    S.steady += 1;
    S.bestSteady = Math.max(S.bestSteady, S.steady);
  }

  const reached = [];
  for (const m of MILESTONES) {
    if (S.unlocked[m.id] || !isReached(m)) continue;
    S.unlocked[m.id] = today;
    reached.push(m);
    if (S.pinned === m.id) S.pinned = null;
  }
  save();
  modal.log(`${game.instance}: ${formatTime(minutes)}. ${reachedCount()} of ${MILESTONES.length} reached.`);
  announce(reached);
  recap(game, minutes, reached);
  draw();
});

function isReached(m) {
  if (m.flag) return Boolean(S.flags[m.flag]);
  const [have, need] = m.goal(S);
  return have >= need;
}

const reachedCount = () => MILESTONES.filter((m) => S.unlocked[m.id]).length;

function rank() {
  const share = reachedCount() / MILESTONES.length;
  let name = RANKS[0][1];
  for (const [at, title] of RANKS) if (share >= at) name = title;
  return name;
}

// ------------------------------------------------------------ telling the player

function announce(reached) {
  if (reached.length === 0) return;
  const big = reached.filter((m) => m.big);
  const say = modal.options.notifications === "Nothing" ? [] : modal.options.notifications === "Only the big ones" ? big : reached;
  if (modal.notify && say.length === 1) modal.notify(`Milestone: ${say[0].name}`, say[0].text);
  else if (modal.notify && say.length > 1) modal.notify(`${say.length} new milestones`, say.map((m) => m.name).join(", "));
  if (modal.popup && modal.options.celebrate && big.length > 0) {
    modal.popup({
      title: big.length === 1 ? big[0].name : `${big.length} big milestones`,
      text: big.map((m) => m.text).join(" "),
      body: ui.column(ui.progress(reachedCount() / MILESTONES.length, `${reachedCount()} of ${MILESTONES.length} reached. Your rank: ${rank()}`)),
      buttons: [{ text: "Nice", style: "primary" }],
    });
  }
}

function recap(game, minutes, reached) {
  if (!modal.popup || !modal.options.recap) return;
  const next = nextOne();
  modal.popup({
    title: `${formatTime(minutes)} in ${game.instance}`,
    text: `This week: ${formatTime(weekMinutes())}. Days in a row: ${S.streak}.`,
    body: ui.column(
      ...reached.map((m) => ui.badge(`New: ${m.name}`)),
      ...(next ? [ui.progress(next.share, `Next: ${next.m.name}, ${progressText(next)}`)] : [])),
    buttons: [{ text: "Close" }],
  });
}

function progressText(n) {
  return n.m.time ? `${formatTime(n.have)} of ${formatTime(n.need)}` : `${Math.floor(n.have)} of ${n.need}`;
}

const progressOf = (m) => {
  const [have, need] = m.goal(S);
  return { m, have, need, share: Math.min(have / need, 0.999) };
};

// The pinned one, or the one still to reach that's closest (among those with a count to go by)
function nextOne() {
  const pinned = MILESTONES.find((m) => m.id === S.pinned && !S.unlocked[m.id] && !m.flag);
  if (pinned) return progressOf(pinned);
  return closest(1)[0] ?? null;
}

function closest(count) {
  return MILESTONES.filter((m) => !S.unlocked[m.id] && !m.flag && !m.secret).map(progressOf)
    .sort((a, b) => b.share - a.share).slice(0, count);
}

function showCard() {
  if (!modal.home) return;
  const count = reachedCount();
  const total = MILESTONES.length;
  const ids = MILESTONES.filter((m) => S.unlocked[m.id]).sort((a, b) => (S.unlocked[a.id] < S.unlocked[b.id] ? -1 : 1));
  const latest = ids[ids.length - 1];
  const mode = modal.options.card;
  const title = mode === "My rank and time" ? `${rank()}: ${formatTime(S.minutes)} played`
    : mode === "This week" ? `${formatTime(weekMinutes())} this week`
    : count === total ? "Every milestone reached"
    : `${count} of ${total} milestones`;
  let text = latest ? `Latest: ${latest.name}.` : "Play a game to reach your first.";
  const next = nextOne();
  if (mode === "The next milestone" && next && S.sessions > 0) text = `Next: ${next.m.name}, ${progressText(next)}.`;
  if (mode === "This week") text = S.streak > 1 ? `${S.streak} days in a row.` : `${count} of ${total} milestones.`;
  modal.home.card({ title, text, icon: "trophy" });
}

// ------------------------------------------------------------ the sidebar

function showLine() {
  if (!modal.sidebarEdit) return;
  const mode = modal.options.line;
  const quietly = (p) => { p?.catch?.((e) => modal.log(e.message)); };
  if (mode === "Nothing") return quietly(modal.sidebarEdit.clear());
  const next = nextOne();
  if (mode === "My rank" || !next) {
    quietly(modal.sidebarEdit.line({ title: rank(), text: `${reachedCount()} of ${MILESTONES.length} milestones`, icon: "trophy", progress: reachedCount() / MILESTONES.length }));
  } else {
    quietly(modal.sidebarEdit.line({ title: next.m.name, text: progressText(next), icon: "trophy", progress: next.share }));
  }
}

// ------------------------------------------------------------ its page

let filter = "All";

function weekChart() {
  const names = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
  const now = dayOf(new Date());
  const days = thisWeek();
  while (days.length < 7) {
    const last = days[days.length - 1];
    days.push(new Date(last.getFullYear(), last.getMonth(), last.getDate() + 1));
  }
  const most = Math.max(60, ...days.map((d) => S.dayMinutes[dayOf(d)] ?? 0));
  return ui.chart(days.map((d) => {
    const minutes = S.dayMinutes[dayOf(d)] ?? 0;
    return { text: names[d.getDay()], value: minutes / most, selected: dayOf(d) === now, title: `${names[d.getDay()]}: ${minutes > 0 ? formatTime(minutes) : "not played"}` };
  }), { height: 96 });
}

function topInstances() {
  const entries = Object.entries(S.byInstance).sort((a, b) => b[1] - a[1]).slice(0, 5);
  if (entries.length === 0) return ui.empty("Nothing yet", "Play a game and it shows here.", "gamepad-2");
  return ui.rows(...entries.map(([name, minutes]) => ui.item({ title: name, aside: formatTime(minutes), icon: "layers" }, ui.progress(minutes / entries[0][1]))));
}

function milestoneItem(m) {
  const done = Boolean(S.unlocked[m.id]);
  const hidden = m.secret && !done && !modal.options.secrets;
  if (hidden) return ui.item({ title: "Secret", text: "Keep playing to find out.", icon: "star" });
  const badges = [];
  if (m.big) badges.push("Big one");
  if (m.secret) badges.push("Secret");
  if (S.pinned === m.id) badges.push("Pinned");
  const pinnable = !done && !m.flag;
  const item = {
    title: m.name,
    text: m.text,
    badges,
    icon: done ? "check" : CATEGORIES.find((c) => c.id === m.cat).icon,
    color: done ? "success" : undefined,
    aside: done ? S.unlocked[m.id] : undefined,
  };
  if (!pinnable) return ui.item(item);
  const n = progressOf(m);
  item.onPress = () => {
    S.pinned = S.pinned === m.id ? null : m.id;
    save();
    draw();
  };
  return ui.item(item, ui.progress(n.share, progressText(n)));
}

function askToStartOver() {
  const startOver = () => {
    S = blank({});
    if (modal.storage) modal.storage.remove("state");
    draw();
  };
  if (modal.popup) {
    modal.popup({
      title: "Start over?",
      text: "This forgets every milestone and all your stats. It can't be undone.",
      buttons: [{ text: "Keep them" }, { text: "Start over", style: "primary", onPress: startOver }],
    });
  } else startOver();
}

function page() {
  const count = reachedCount();
  const shown = MILESTONES.filter((m) => filter === "All" || (filter === "Reached") === Boolean(S.unlocked[m.id]));
  const pinned = MILESTONES.find((m) => m.id === S.pinned);
  const pick = (name) => ({ text: name, selected: filter === name, onPress: () => { filter = name; draw(); } });
  return ui.column(
    ui.hero(
      { title: rank(), subtitle: `${count} of ${MILESTONES.length} milestones reached.` },
      ui.ring(count / MILESTONES.length, `${Math.round((count / MILESTONES.length) * 100)}%`, { subtitle: "reached" }),
    ),
    ui.grid(
      ui.stat(formatTime(S.minutes), "Time played", { icon: "clock", subtitle: `${S.sessions} ${S.sessions === 1 ? "game" : "games"}, ${S.daysPlayed} ${S.daysPlayed === 1 ? "day" : "days"}` }),
      ui.stat(formatTime(S.longest), "Longest game", { icon: "flame" }),
      ui.stat(`${S.streak} ${S.streak === 1 ? "day" : "days"}`, "In a row", { icon: "calendar", subtitle: `Your best is ${S.bestStreak}` }),
      ui.stat(`${S.instances.length}`, "Instances played", { icon: "layers", subtitle: `${S.versions.length} versions, ${S.loaders.length} loaders` }),
    ),
    ui.section("This week", { aside: formatTime(weekMinutes()) }, weekChart()),
    ui.section("Most played", {}, topInstances()),
    ui.section(pinned ? `Your goal: ${pinned.name}` : "Closest to reaching", pinned ? {} : { subtitle: "Press a milestone to pin it as your goal, here, on Home and in the sidebar." },
      ui.rows(...(pinned ? [milestoneItem(pinned)] : closest(3).map((n) => milestoneItem(n.m))))),
    ui.tabs([pick("All"), pick("Still to reach"), pick("Reached")]),
    ...CATEGORIES.flatMap((c) => {
      const inside = shown.filter((m) => m.cat === c.id);
      return inside.length === 0 ? [] : [ui.section(c.title, { aside: `${inside.filter((m) => S.unlocked[m.id]).length} of ${inside.length}` }, ui.rows(...inside.map(milestoneItem)))];
    }),
    ui.divider(),
    ui.row(ui.button("Start over", askToStartOver, "ghost")),
  );
}

function draw() {
  showCard();
  showLine();
  if (modal.sidebar) modal.sidebar.refresh();
}

if (modal.sidebar) modal.sidebar.render(page);
showCard();
showLine();