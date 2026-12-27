const micTypes = ["Dynamic", "Ribbon", "Condenser"];
function newCab() {
  return {
    blend: 50,
    mics: [
      {
        type: 0,
        invert: false,
        position: 30,
        angle: 12,
        distance: 20,
        bearing: -0.8,
      },
      {
        type: 1,
        invert: false,
        position: 72,
        angle: 36,
        distance: 65,
        bearing: 2.5,
      },
    ],
  };
}
function cabinet(stage, parent) {
  const cab = stage.cab;
  parent.innerHTML = `<div class="speaker-panel"><div class="speaker"></div><p>Drag a mic · Wheel: distance · Shift + wheel: angle</p></div>
 <div class="mixer"><div class="strip"><b>MIC PLACEMENT</b><button id="center">Center</button><button id="edge">Edge</button></div>
 <div id="tracks"></div><div class="blend"><b>A</b><input type="range" aria-label="Mic blend" value="${cab.blend}"><b>B</b><output></output></div></div>`;
  const blend = $(".blend input");
  function levels() {
    $(".blend output").textContent = `${100 - cab.blend}% / ${cab.blend}%`;
  }
  blend.oninput = () => {
    cab.blend = +blend.value;
    levels();
    dirty();
  };
  levels();
  const paints = cab.mics.map((mic, i) => {
    const letter = "AB"[i],
      color = ["#ff6755", "#80bfff"][i];
    const pin = document.createElement("button");
    pin.className = "pin";
    pin.style.setProperty("--mic", color);
    pin.textContent = letter;
    pin.setAttribute("aria-label", "Move mic " + letter);
    $(".speaker").append(pin);
    const track = document.createElement("section");
    track.style.setProperty("--mic", color);
    $("#tracks").append(track);
    const fields = ["position", "angle", "distance"];
    track.innerHTML = `<div class="strip"><b>MIC ${letter}</b><select aria-label="Mic ${letter} type">${micTypes.map((t) => `<option>${t}</option>`).join("")}</select><button aria-label="Invert mic ${letter} polarity" title="Invert polarity" aria-pressed="${mic.invert}">Ø</button></div>
 <div class="track-body"><div>${fields.map((n, k) => `<label>${["Position", "Angle", "Distance"][k]}<input aria-label="Mic ${letter} ${n}" type="range" max="${k === 1 ? 60 : 100}"><output></output></label>`).join("")}</div>
 <svg class="profile" viewBox="0 0 170 100" aria-label="Mic ${letter} side view"><path d="M15 8v84M20 15l12 22v26L20 85" stroke="#999" stroke-width="4" fill="none"/><path d="M34 50H165" stroke="#888" stroke-dasharray="3 4"/><g fill="var(--mic)"><rect y="-9" width="15" height="18" rx="5"/><path d="M17 -6H52v12H17Z"/></g><path class="measure" stroke="var(--mic)" fill="none"/></svg></div>`;
    const type = track.querySelector("select");
    type.selectedIndex = mic.type;
    type.onchange = () => {
      mic.type = type.selectedIndex;
      dirty();
    };
    const phase = track.querySelector("button");
    phase.onclick = () => {
      mic.invert = !mic.invert;
      phase.setAttribute("aria-pressed", mic.invert);
      dirty();
    };
    const inputs = track.querySelectorAll("input");
    function paint() {
      inputs.forEach((input, k) => {
        input.value = mic[fields[k]];
        const text = input.value + (k === 1 ? "°" : "%");
        input.nextElementSibling.textContent = text;
        input.setAttribute("aria-valuetext", text);
      });
      pin.style.left = 50 + mic.position * 0.46 * Math.cos(mic.bearing) + "%";
      pin.style.top = 50 + mic.position * 0.46 * Math.sin(mic.bearing) + "%";
      pin.style.setProperty("--halo", `${3 + mic.distance * 0.13}px`);
      // Keep both handles reachable when the two capsules occupy the same point.
      const pins = document.querySelectorAll(".pin");
      if (pins.length === 2) {
        const dx = pins[0].offsetLeft - pins[1].offsetLeft;
        const dy = pins[0].offsetTop - pins[1].offsetTop;
        const overlap = Math.hypot(dx, dy) < 29;
        pins[0].style.translate = overlap ? (dx < 0 ? "-15px" : "15px") : "";
        pins[1].style.translate = overlap ? (dx < 0 ? "15px" : "-15px") : "";
      }
      const x = 40 + mic.distance * 0.7;
      track
        .querySelector("g")
        .setAttribute("transform", `translate(${x} 50) rotate(${-mic.angle})`);
      track
        .querySelector(".measure")
        .setAttribute("d", `M32 62v10m0 -5H${x}m0 -5v10`);
    }
    inputs.forEach((input, k) => {
      input.oninput = () => {
        mic[fields[k]] = +input.value;
        paint();
        dirty();
      };
    });
    function place(e) {
      const rect = pin.parentElement.getBoundingClientRect(),
        x = e.clientX - rect.left - rect.width / 2,
        y = e.clientY - rect.top - rect.height / 2;
      mic.position = Math.min(
        100,
        Math.round(Math.hypot(x, y) / (0.0046 * pin.parentElement.clientWidth)),
      );
      mic.bearing = Math.atan2(y, x);
      paint();
      dirty();
    }
    pin.onpointerdown = (e) => pin.setPointerCapture(e.pointerId);
    pin.onpointermove = (e) => {
      if (pin.hasPointerCapture(e.pointerId)) place(e);
    };
    pin.onwheel = (e) => {
      e.preventDefault();
      const k = e.shiftKey ? "angle" : "distance";
      mic[k] = Math.max(
        0,
        Math.min(e.shiftKey ? 60 : 100, mic[k] - Math.sign(e.deltaY) * 2),
      );
      paint();
      dirty();
    };
    pin.onkeydown = (e) => {
      if (e.key.startsWith("Arrow")) {
        e.preventDefault();
        inputs[0].stepUp(["ArrowRight", "ArrowUp"].includes(e.key) ? 1 : -1);
        inputs[0].oninput();
      }
    };
    pin.ondblclick = () => {
      Object.assign(mic, {
        position: 50,
        angle: 0,
        distance: 100,
        bearing: i ? 2.5 : -0.8,
      });
      paint();
      dirty();
    };
    paint();
    return paint;
  });
  for (const [id, value] of [
    ["center", 0],
    ["edge", 100],
  ])
    $("#" + id).onclick = () => {
      cab.mics.forEach((m, i) => {
        m.position = value;
        paints[i]();
      });
      dirty();
    };
}
const aliases = {
  Blend: "Mix",
  Time: "Decay",
  Delay: "Time",
  FBack: "Feedback",
  Thresh: "Threshold",
  PreDelay: "Pre-Delay",
  LowCut: "Low Cut",
  HighCut: "High Cut",
  High: "High Cut",
  Low: "Low Cut",
  Makeup: "Makeup Gain",
  FrqWidth: "Width",
  Sub: "Octave Down",
  Up: "Octave Up",
  Strength: "Reduction",
  Soft: "Soft Knee",
  Warm: "Warmth",
  HiLo: "Filter Bias",
  Reverse: "Sweep down",
};
function scale([key, unit, min, max, , power = 1], n) {
  const raw = min + (max - min) * Math.pow(n / 10, power);
  const round = (places = 1) => +raw.toFixed(places);
  switch (unit) {
    case "dial":
      return n.toFixed(1);
    case "ct":
      return `${Math.round(100 * raw)} ct`;
    case "fraction":
      return Math.round(raw * 100) + "%";
    case "%":
      return Math.round(raw) + "%";
    case "s":
      return raw.toFixed(2) + " s";
    case "Hz":
      if ((key === "HighCut" && n === 10) || (key === "LowCut" && n === 0))
        return "Off";
      return raw >= 1000
        ? +(raw / 1000).toFixed(2) + " kHz"
        : round(max > 20 ? 0 : 2) + " Hz";
    case "×":
    case ":1":
      return round(2) + unit;
    case "st":
      return round(key === "Shift" ? 0 : 1) + " st";
    default:
      return round() + " " + unit;
  }
}
function defaults(name) {
  return pedals[name].map(([, kind, min, max, value, power = 1]) =>
    kind === "choice" || kind === "file"
      ? value
      : 10 * Math.pow((value - min) / (max - min), 1 / power),
  );
}
function stompbox(stage, parent) {
  const name = stage.model,
    graphic = name.endsWith("EQ-7");
  const defs = stage.capture ? captureDials : pedals[name],
    values = stage.values;
  parent.innerHTML = `<div class="stomp"><small>PeStal · ${graphic ? "Graphic EQ" : "Effects"}</small><h2>${name}</h2><div class="pedal-controls ${graphic ? "graphic" : ""}"></div><button class="foot" aria-label="Toggle ${name}" aria-pressed="${stage.on}"></button></div>`;
  if (stage.capture) showCapture(stage);
  $(".foot").onclick = () => $("#power").click();
  const controls = $(".pedal-controls");
  defs.forEach((def, i) => {
    const [key, unit] = def;
    const label =
      name === "AutoWah" && key === "Level"
        ? "Mix"
        : name === "Delay" && key === "Mix"
          ? "Echo Level"
          : aliases[key] || key;
    const item = document.createElement("label");
    if (graphic) {
      item.innerHTML = `${key}<input aria-label="${key}" type="range" orient="vertical" min="0" max="10" step="0.01" value="${values[i]}"><output>${scale(def, values[i])}</output>`;
      const input = item.querySelector("input");
      input.oninput = () => {
        values[i] = +input.value;
        item.querySelector("output").textContent = scale(def, values[i]);
        dirty();
      };
      input.ondblclick = () => {
        input.value = 5;
        input.oninput();
      };
    } else if (unit === "switch") {
      item.innerHTML = `${label}<input type="checkbox" ${values[i] ? "checked" : ""}>`;
      item.firstElementChild.onchange = (e) => {
        values[i] = e.target.checked ? 10 : 0;
        dirty();
      };
    } else if (unit === "choice" || unit === "file") {
      const choices =
        unit === "choice"
          ? ["20 ms", "30 ms", "40 ms", "60 ms"]
          : ["Room IR", "Hall IR"];
      item.innerHTML = `${label}<select>${choices.map((o) => `<option>${o}</option>`).join("")}</select>`;
      if (unit === "file" && stage.file)
        item.firstElementChild.add(new Option(stage.file));
      item.firstElementChild.selectedIndex = values[i];
      item.firstElementChild.onchange = (e) => {
        values[i] = e.target.selectedIndex;
        dirty();
      };
    } else {
      dial(label, i, values, controls, def);
      return;
    }
    controls.append(item);
  });
}
