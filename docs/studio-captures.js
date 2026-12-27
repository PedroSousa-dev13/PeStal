// Use the same token boundaries, priority and ambiguity fallback as PedalProfile.cs.
function words(text) {
  return text
    .replace(/([a-z])([A-Z])/g, "$1 $2")
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, " ")
    .trim();
}
const tokens = Object.entries(profiles)
  .filter(([key]) => key !== "Capture")
  .flatMap(([key, { aliases }]) =>
    [...aliases, key, key.toLowerCase()].map((s) => [words(s), key]),
  )
  .sort(([a], [b]) => b.length - a.length);
function identify(stem, metadata) {
  for (const text of [
    ...["effect_type", "pedal_type", "gear_type", "gear_model", "name"].map(
      (k) => metadata?.[k],
    ),
    stem,
  ]) {
    if (typeof text !== "string") continue;
    let padded = ` ${words(text)} `,
      match;
    for (const [token, family] of tokens) {
      const term = ` ${token} `;
      if (!padded.includes(term)) continue;
      if (match && match !== family) return "Capture";
      match = family;
      padded = padded.replaceAll(term, " ");
    }
    if (match) return match;
  }
  return "Capture";
}
const captureDials = [
  ["Gain", "dB", -40, 40, 0],
  ["Volume", "dB", -40, 40, 0],
  ["Quality", "fraction", 0, 1, 1],
];
function pedalDefaults(stage) {
  return stage.capture ? [5, 5, 10] : defaults(stage.model);
}
function familyOf(stage) {
  if (!stage.capture) return stage.model;
  const saved = localStorage.getItem(stage.capture.key);
  return Object.hasOwn(profiles, saved) ? saved : stage.capture.family;
}
function showCapture(stage) {
  const { capture } = stage;
  const family = familyOf(stage);
  const box = $(".stomp");
  box.querySelector("small").textContent = `PeStal · ${capture.format} capture`;
  box.querySelector("h2").textContent = family;
  const tag = document.createElement("p");
  tag.className = "capture-name";
  tag.textContent = capture.name;
  box.querySelector("h2").after(tag);
  const chooser = document.createElement("select");
  chooser.setAttribute("aria-label", "Pedal appearance");
  chooser.add(new Option(`Auto · ${capture.family}`, ""));
  for (const skin of Object.keys(profiles)) chooser.add(new Option(skin, skin));
  chooser.value = localStorage.getItem(capture.key) || "";
  chooser.onchange = () => {
    if (chooser.value) localStorage.setItem(capture.key, chooser.value);
    else localStorage.removeItem(capture.key);
    render();
  };
  const field = document.createElement("label");
  field.className = "appearance";
  field.append("Appearance ", chooser);
  box.append(field);
}
async function inspectFile(file) {
  const format = file.name.split(".").pop().toLowerCase();
  if (!["nam", "aidax", "json", "wav"].includes(format))
    throw Error("Use a NAM, AIDA-X, JSON model or WAV response.");
  if (format === "wav") {
    const header = await file.slice(0, 12).text();
    if (
      file.size < 44 ||
      !header.startsWith("RIFF") ||
      !header.endsWith("WAVE")
    )
      throw Error("Not a WAV response.");
    return { wav: true };
  }
  if (file.size > 32 * 1024 * 1024)
    throw Error("Preview limit: 32 MB. Use the desktop app for larger models.");
  const data = JSON.parse(await file.text());
  const valid =
    format === "nam"
      ? typeof data?.architecture === "string" &&
        data.config &&
        data.version &&
        (data.weights?.length ||
          ["SlimmableContainer", "Sequential"].includes(data.architecture))
      : Array.isArray(data?.layers) &&
        data.layers.length >= 2 &&
        data.layers[0]?.weights?.length;
  if (!valid) throw Error("Not a supported capture.");
  return {
    family: identify(file.name.replace(/\.[^.]+$/, ""), data.metadata),
    name: file.name,
    format: format === "nam" ? "NAM" : "AIDA-X",
    key: `pestal-skin:${file.name}:${file.size}:${file.lastModified}`,
  };
}
async function importFile(file, slot) {
  if (!file) return;
  const rig = state[snap];
  try {
    const info = await inspectFile(file);
    if (rig !== state[snap]) return;
    if (slot === 3 && !info.wav)
      throw Error("Drop a WAV on the cabinet, or a model on a pedal or amp.");
    if (slot === 2 && info.wav)
      throw Error("Drop a WAV on the cabinet or a pedal.");
    if (slot === 2 || slot === 3) {
      rig[slot].file = file.name;
    } else if (info.wav)
      rig[slot] = {
        on: true,
        model: "ConvoReverb",
        values: [2, ...defaults("ConvoReverb").slice(1)],
        file: file.name,
      };
    else
      rig[slot] = {
        on: true,
        capture: info,
        model: "Capture",
        values: [5, 5, 10],
      };
    dirty();
    openStage(slot);
  } catch (error) {
    message(
      error instanceof SyntaxError
        ? "Unreadable capture. Choose a NAM or AIDA-X file."
        : error.message,
    );
  }
}
function browse(slot) {
  const input = document.createElement("input");
  input.type = "file";
  input.accept =
    slot === 2
      ? ".nam,.aidax,.json"
      : slot === 3
        ? ".wav"
        : ".nam,.aidax,.json,.wav";
  input.onchange = () => importFile(input.files[0], slot);
  input.click();
}
document.addEventListener("dragover", (e) => {
  if (e.dataTransfer.types.includes("Files")) e.preventDefault();
});
document.addEventListener("drop", (e) => {
  e.preventDefault();
  const files = e.dataTransfer.files;
  if (files.length !== 1) return message("Choose one file per slot.");
  const tile = e.target.closest(".mod");
  const slot = tile
    ? [...document.querySelectorAll(".mod")].indexOf(tile)
    : selection === 3 && /\.wav$/i.test(files[0].name)
      ? 3
      : pedalSlot();
  importFile(files[0], slot);
});
