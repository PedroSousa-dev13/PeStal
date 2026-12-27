const workspace = document.getElementById("workspace");
const slots = [0, 1, 4, 5];
function pedalSlot() {
  return slots.includes(selection) ? selection : 1;
}
function openStage(i) {
  workspace.close();
  selection = i;
  render();
}
function page(title, html) {
  workspace.innerHTML = `<div class="strip"><small>PeStal / Studio</small><button aria-label="Close" onclick="workspace.close()">×</button></div><h2 id="pageTitle"></h2>${html}`;
  document.getElementById("pageTitle").textContent = title;
  if (!workspace.open) workspace.showModal();
}
function message(text) {
  page(
    "Studio",
    '<p id="notice"></p><button onclick="workspace.close()">OK</button>',
  );
  $("#notice").textContent = text;
}
function library() {
  page(
    "Library",
    `<div class="tools"><button onclick="browse(2)">My amps · NAM</button><button onclick="browse(3)">Cabinet · WAV</button></div>
 <p>Replace a pedal or load a capture. Files stay on this device; only names and settings are saved.</p>
 <div class="tools"><select id="destination" aria-label="Pedal destination"></select><button id="loadCapture">Load pedal / reverb IR</button></div><input type="search" placeholder="Find an effect" aria-label="Find an effect"><div id="models"></div>`,
  );
  const dest = $("#destination");
  slots.forEach((i, index) =>
    dest.add(
      new Option(
        `${index < 2 ? "Pre" : "Post"} ${(index % 2) + 1} · ${familyOf(state[snap][i])}`,
        i,
      ),
    ),
  );
  dest.value = pedalSlot();
  $("#loadCapture").onclick = () => browse(+dest.value);
  for (const key of Object.keys(pedals)) {
    const btn = document.createElement("button");
    btn.textContent = key;
    btn.style.borderLeft = `4px solid ${profiles[key].color}`;
    btn.onclick = () => {
      selection = +dest.value;
      modelSelector.value = key;
      modelSelector.onchange();
      workspace.close();
    };
    $("#models").append(btn);
  }
  $("#workspace input").oninput = (e) => {
    for (const btn of $("#models").children)
      btn.hidden = !btn.textContent
        .toLowerCase()
        .includes(e.target.value.toLowerCase());
  };
}
function routing() {
  const rig = state[snap];
  const lanes = (rig[2].lanes ??= [{ level: 100 }]);
  const active = rig[2].active ?? 0;
  page(
    "Parallel amps",
    `<p>Shared input → parallel amps → shared output. Select a lane to edit its amp and microphones.</p><div id="lanes"></div><button id="addLane" ${lanes.length === 4 ? "disabled" : ""}>+ Add amp</button> <button onclick="library()">Shared pedals</button>`,
  );
  function switchLane(i) {
    if (i !== active) {
      const { lanes, active: old, ...amp } = rig[2];
      lanes[active].pair = [amp, rig[3]];
      const [next, cab] = lanes[i].pair;
      delete lanes[i].pair;
      rig[2] = { ...next, lanes, active: i };
      rig[3] = cab;
      dirty();
      render();
    }
  }
  lanes.forEach((lane, i) => {
    const row = document.createElement("div");
    row.className = "lane";
    const letter = "ABCD"[i];
    row.innerHTML = `<b>${letter}</b><button>Amp</button><button>Cab</button><input type="range" aria-label="Lane ${letter} mix" value="${lane.level}"><output>${lane.level}%</output>`;
    row.classList.toggle("selected", i === active);
    row.querySelectorAll("button").forEach(
      (btn, j) =>
        (btn.onclick = () => {
          switchLane(i);
          openStage(j + 2);
        }),
    );
    row.querySelector("input").oninput = (e) => {
      lane.level = +e.target.value;
      row.querySelector("output").textContent = lane.level + "%";
      dirty();
    };
    if (i !== active) {
      const remove = document.createElement("button");
      remove.textContent = "Remove";
      remove.onclick = () => {
        lanes.splice(i, 1);
        if (i < active) rig[2].active--;
        dirty();
        render();
        routing();
      };
      row.append(remove);
    }
    $("#lanes").append(row);
  });
  $("#addLane").onclick = () => {
    lanes.push({
      level: 100,
      pair: structuredClone(baseline[snap].slice(2, 4)),
    });
    switchLane(lanes.length - 1);
    routing();
  };
}
const tunings = {
  "E Standard": "E A D G B E",
  "Drop D": "D A D G B E",
  "Eb Standard": "Eb Ab Db Gb Bb Eb",
  "Drop C#": "C# G# C# F# A# D#",
  "D Standard": "D G C F A D",
  "Drop C": "C G C F A D",
  "C# Standard": "C# F# B E G# C#",
  "Drop B": "B F# B E G# C#",
  "C Standard": "C F Bb Eb G C",
  "Drop A": "A E A D F# B",
  "Open G": "D G D G B D",
  "Open D": "D A D F# A D",
  DADGAD: "D A D G A D",
  Chromatic: "C C# D D# E F F# G G# A A# B",
};
function tuner() {
  page(
    "Tuner",
    `<select aria-label="Tuning" id="tuning"></select><div class="meter"><small>String target</small><strong></strong><div></div>−50　 ·　 −25　 ·　 0　 ·　 +25　 ·　 +50</div><div id="strings" class="tools"></div><p>Reference only · audio input is off in the preview.</p>`,
  );
  const select = $("#tuning");
  for (const key in tunings) select.add(new Option(key));
  select.onchange = () => {
    $("#strings").replaceChildren();
    tunings[select.value].split(" ").forEach((note, i) => {
      const b = document.createElement("button");
      b.textContent = note;
      b.onclick = () => {
        $(".meter strong").textContent = note;
        for (const el of $("#strings").children)
          el.classList.toggle("selected", el === b);
      };
      $("#strings").append(b);
      if (!i) b.click();
    });
  };
  select.onchange();
}
function presetsPage() {
  page(
    "Presets",
    `<p>Save the five snapshots together in this browser. Factory presets can be reset but not deleted.</p><div id="bank"></div><div class="tools"><input id="presetName" maxlength="64" aria-label="Preset name"><button id="copy">Save as</button><button id="rename">Rename</button><button id="delete">Delete</button></div>`,
  );
  const current = preset.selectedIndex;
  const field = $("#presetName");
  field.value = preset.selectedOptions[0].text;
  [...preset.options].forEach((o, i) => {
    const b = document.createElement("button");
    b.textContent = o.text;
    b.classList.toggle("selected", i === current);
    b.onclick = () => {
      if (i !== current) {
        preset.selectedIndex = i;
        load();
      }
      workspace.close();
    };
    $("#bank").append(b);
  });
  const storeNames = () =>
    localStorage.setItem(
      "studio-names",
      JSON.stringify([...preset.options].slice(3).map((o) => o.text)),
    );
  function edit(copy) {
    const name = field.value.trim();
    if (!name || [...preset.options].some((o) => o.text === name)) {
      field.setCustomValidity("Choose a unique name.");
      field.reportValidity();
      return;
    }
    if (copy) {
      preset.add(new Option(name));
      preset.selectedIndex = preset.length - 1;
    } else preset.selectedOptions[0].text = name;
    storeNames();
    save.click();
    workspace.close();
  }
  field.oninput = () => field.setCustomValidity("");
  $("#rename").disabled = current < 3;
  $("#rename").onclick = () => edit(false);
  $("#copy").onclick = () => edit(true);
  $("#delete").textContent = current < 3 ? "Reset" : "Delete";
  $("#delete").onclick = () => {
    page(
      "Discard this preset?",
      `<p>This removes the local changes to all five snapshots.</p><button onclick="presetsPage()">Cancel</button> <button id="confirm">Confirm</button>`,
    );
    $("#confirm").onclick = () => {
      const key = (i) => "pestal-studio-v2-" + i;
      if (current >= 3) {
        for (let i = current; i < preset.length - 1; i++)
          localStorage.setItem(key(i), localStorage.getItem(key(i + 1)));
        localStorage.removeItem(key(preset.length - 1));
        preset.remove(current);
        storeNames();
        preset.selectedIndex = 0;
      } else localStorage.removeItem(key(current));
      load();
      workspace.close();
    };
  };
}
function audio() {
  page(
    "Audio settings",
    `<p>Preview only · these settings do not change your audio device.</p><form id="settings"></form>`,
  );
  const values = JSON.parse(localStorage.getItem("studio-audio") || "{}");
  const form = $("#settings");
  for (const [key, options] of Object.entries({
    Driver: ["ASIO", "WASAPI", "JACK", "None"],
    Device: ["Preview device"],
    "Sample rate": ["48 kHz", "44.1 kHz", "96 kHz"],
    Buffer: ["64", "128", "256", "512"],
    Input: ["Input 1", "Inputs 1 + 2"],
    Oversampling: ["1×", "2×", "4×"],
    Analyzer: ["Off", "Spectrum", "Waveform"],
  })) {
    const line = document.createElement("label");
    line.textContent = key;
    const select = document.createElement("select");
    select.name = key;
    options.forEach((o) => select.add(new Option(o)));
    select.value = values[key] || options[0];
    line.append(select);
    form.append(line);
  }
  form.insertAdjacentHTML(
    "beforeend",
    '<label>Input trim<input name="trim" type="range" min="0" max="200"></label><button>Apply preview</button>',
  );
  form.elements.trim.value = values.trim ?? 100;
  form.onsubmit = (e) => {
    e.preventDefault();
    localStorage.setItem(
      "studio-audio",
      JSON.stringify(Object.fromEntries(new FormData(form))),
    );
    workspace.close();
  };
}
function midi() {
  page(
    "MIDI map",
    `<p>Mock controller assignments · no MIDI device connected.</p><form id="mapping"><label>Parameter<select id="parameter"></select></label><label>Controller (CC)<input required type="number" min="0" max="127"></label><button>Map</button> <button type="button" id="clear">Clear</button><p role="status"></p></form>`,
  );
  const mappings = JSON.parse(localStorage.getItem("studio-midi") || "{}");
  const control = $("#parameter"),
    cc = $("#mapping input");
  state[snap].forEach((s, i) => {
    const name = s.model || stages[i][1];
    const keys = s.cab
      ? [
          "Mic A Position",
          "Mic A Distance",
          "Mic A Angle",
          "Mic B Position",
          "Mic B Distance",
          "Mic B Angle",
          "Blend",
        ]
      : s.model
        ? (s.capture ? captureDials : pedals[name])
            .filter((d) => d[1] !== "file")
            .map((d) => d[0])
        : stages[2][4].split(" ");
    keys.forEach((k) => control.add(new Option(`${i + 1} · ${name} / ${k}`)));
  });
  control.onchange = () => {
    cc.value = mappings[control.value] ?? "";
    $("#mapping p").textContent = "";
  };
  control.onchange();
  const saveMap = () => {
    localStorage.setItem("studio-midi", JSON.stringify(mappings));
    $("#mapping p").textContent = cc.value
      ? "Mapped to CC " + cc.value
      : "Mapping cleared";
  };
  $("#mapping").onsubmit = (e) => {
    e.preventDefault();
    mappings[control.value] = cc.value;
    saveMap();
  };
  $("#clear").onclick = () => {
    delete mappings[control.value];
    cc.value = "";
    saveMap();
  };
}
function help() {
  page(
    "Controls & shortcuts",
    `<p>1 – 4 · Amp, Cabinet, Effects, Tuner<br>Drag a dial vertically. Shift for fine adjustment. Double-click to reset.<br>Drop a NAM on a pedal to use its capture, or directly on the amp tile for an amp. WAV files on pedals load reverb.</p><button onclick="tour(0)">Show tour</button> <button onclick="welcome()">Welcome</button>`,
  );
}
function welcome() {
  page(
    "PeStal Studio",
    `<div id="splash"></div><p>Design preview · no audio processing</p><button onclick="tour(0)">Start tour</button>`,
  );
  $("#splash").append($(".logo").cloneNode(true));
}
function tour(i) {
  const tips = [
    "Amp · choose a model. Routing lets you edit up to four amp and cabinet pairs.",
    "Cabinet · drag each mic on the speaker. Use the side view to check tilt and distance.",
    "Effects · Library replaces a pedal. Appearance changes a capture’s look, never its processor.",
  ];
  page(
    `Quick tour · ${i + 1}/3`,
    `<p>${tips[i]}</p><button onclick="openStage(${[2, 3, 1][i]})">Open page</button> <button onclick="${i === 2 ? "workspace.close()" : `tour(${i + 1})`}">${i === 2 ? "Finish" : "Next"}</button>`,
  );
}
document.addEventListener("keydown", (e) => {
  if (
    document.querySelector("dialog[open]") ||
    e.target.closest("input,select,textarea") ||
    e.ctrlKey ||
    e.metaKey ||
    e.altKey
  )
    return;
  if (["1", "2", "3", "4"].includes(e.key))
    document.querySelectorAll("nav button")[+e.key - 1].click();
  if (e.key === "F1") {
    e.preventDefault();
    help();
  }
});
