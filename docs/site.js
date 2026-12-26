/* Skydrop site — self-contained, no dependencies, no network calls. */
(function () {
  "use strict";

  var doc = document;
  var root = doc.documentElement;
  var reduceMotion = false;
  try {
    reduceMotion = !!(window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches);
  } catch (e) {}

  function $(sel, ctx) { return (ctx || doc).querySelector(sel); }
  function $$(sel, ctx) { return Array.prototype.slice.call((ctx || doc).querySelectorAll(sel)); }
  function on(el, ev, fn, opts) { if (el) el.addEventListener(ev, fn, opts || false); }
  function clamp(v, lo, hi) { return Math.max(lo, Math.min(hi, v)); }

  window.__skydropReady = true;
  if (!root.classList.contains("js")) root.classList.add("js");

  var sceneRefresh = null;

  /* ------------------------------------------------------------- themes */
  (function theme() {
    try {
      var btn = $("#themeToggle");
      var meta = $('meta[name="theme-color"]');
      if (!btn) return;

      function current() {
        return root.getAttribute("data-theme") === "light" ? "light" : "dark";
      }
      function apply(theme, save) {
        root.setAttribute("data-theme", theme);
        if (meta) meta.setAttribute("content", theme === "light" ? "#f5f8ff" : "#070b18");
        btn.setAttribute("aria-label", theme === "light" ? "Switch to dark theme" : "Switch to light theme");
        btn.setAttribute("title", theme === "light" ? "Switch to dark theme" : "Switch to light theme");
        if (save) {
          try { localStorage.setItem("skydrop-theme", theme); } catch (e) {}
        }
        if (sceneRefresh) sceneRefresh();
      }
      apply(current(), false);
      on(btn, "click", function () {
        apply(current() === "light" ? "dark" : "light", true);
      });
    } catch (e) {}
  })();

  /* ------------------------------------------------------------ mobile nav */
  (function mobileNav() {
    try {
      var btn = $("#navToggle");
      var nav = $("#nav");
      if (!btn || !nav) return;

      function setOpen(open) {
        nav.classList.toggle("open", open);
        btn.setAttribute("aria-expanded", open ? "true" : "false");
        btn.setAttribute("aria-label", open ? "Close menu" : "Open menu");
      }
      on(btn, "click", function (ev) {
        ev.stopPropagation();
        setOpen(!nav.classList.contains("open"));
      });
      $$("a", nav).forEach(function (a) {
        on(a, "click", function () { setOpen(false); });
      });
      on(doc, "click", function (ev) {
        if (!nav.classList.contains("open")) return;
        if (nav.contains(ev.target) || btn.contains(ev.target)) return;
        setOpen(false);
      });
      on(doc, "keydown", function (ev) {
        if (ev.key === "Escape" && nav.classList.contains("open")) {
          setOpen(false);
          btn.focus();
        }
      });
      on(window, "resize", function () {
        if (window.innerWidth > 960) setOpen(false);
      });
    } catch (e) {}
  })();

  /* -------------------------------------------------------- reveal on scroll */
  (function reveal() {
    try {
      var items = $$("[data-reveal]");
      if (!items.length) return;
      if (reduceMotion || !("IntersectionObserver" in window)) {
        items.forEach(function (el) { el.classList.add("in"); });
        return;
      }
      items.forEach(function (el) {
        var parent = el.parentElement;
        var sibs = parent ? $$("[data-reveal]", parent) : [];
        if (sibs.length > 1) {
          var idx = sibs.indexOf(el);
          if (idx > 0) el.style.setProperty("--delay", Math.min(idx, 5) * 65 + "ms");
        }
      });
      var io = new IntersectionObserver(function (entries) {
        entries.forEach(function (entry) {
          if (entry.isIntersecting) {
            entry.target.classList.add("in");
            io.unobserve(entry.target);
          }
        });
      }, { threshold: 0.12, rootMargin: "0px 0px -7% 0px" });
      items.forEach(function (el) { io.observe(el); });
    } catch (e) {
      $$("[data-reveal]").forEach(function (el) { el.classList.add("in"); });
    }
  })();

  /* -------------------------------------------------------------- 3D tilt */
  (function tilt() {
    try {
      if (reduceMotion) return;
      if (window.matchMedia && window.matchMedia("(hover: none)").matches) return;
      $$(".tilt").forEach(function (el) {
        var max = parseFloat(el.getAttribute("data-tilt")) || 6;
        var raf = 0;
        function reset() {
          el.style.setProperty("--rx", "0deg");
          el.style.setProperty("--ry", "0deg");
        }
        on(el, "pointermove", function (ev) {
          if (ev.pointerType === "touch") return;
          if (raf) return;
          var x = ev.clientX, y = ev.clientY;
          raf = requestAnimationFrame(function () {
            raf = 0;
            var r = el.getBoundingClientRect();
            if (!r.width || !r.height) return;
            var px = clamp((x - r.left) / r.width - 0.5, -0.5, 0.5);
            var py = clamp((y - r.top) / r.height - 0.5, -0.5, 0.5);
            el.style.setProperty("--ry", (px * max * 2).toFixed(2) + "deg");
            el.style.setProperty("--rx", (-py * max * 2).toFixed(2) + "deg");
          });
        });
        on(el, "pointerleave", reset);
        on(el, "pointercancel", reset);
      });
    } catch (e) {}
  })();

  /* ----------------------------------------------------------- copy buttons */
  (function copyButtons() {
    try {
      function legacyCopy(text) {
        var ta = doc.createElement("textarea");
        ta.value = text;
        ta.setAttribute("readonly", "");
        ta.style.position = "fixed";
        ta.style.opacity = "0";
        doc.body.appendChild(ta);
        ta.select();
        var ok = false;
        try { ok = doc.execCommand("copy"); } catch (e) {}
        doc.body.removeChild(ta);
        return ok;
      }
      $$(".copy-btn").forEach(function (btn) {
        var timer = 0;
        var label = $("span", btn);
        on(btn, "click", function () {
          var text = btn.getAttribute("data-copy") || "";
          if (!text) return;
          function done(ok) {
            if (!label) return;
            label.textContent = ok ? "Copied" : "Select & copy";
            btn.classList.toggle("copied", ok);
            clearTimeout(timer);
            timer = setTimeout(function () {
              label.textContent = "Copy";
              btn.classList.remove("copied");
            }, 1900);
          }
          if (navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(text).then(function () { done(true); }, function () { done(legacyCopy(text)); });
          } else {
            done(legacyCopy(text));
          }
        });
      });
    } catch (e) {}
  })();

  /* ------------------------------------------------------ intelligence dial */
  (function intelligence() {
    try {
      var buttons = $$(".seg-btn");
      if (!buttons.length) return;
      var presets = {
        fast: {
          name: "Fast", badge: "",
          blurb: "Minimum overhead for quick lookups and simple edits. Reasoning and extended thinking are switched off, with no extra planner turns or token headroom reserved.",
          effort: "Minimal", thinking: "Off", turns: "0", tokens: "0", meter: "18%"
        },
        balanced: {
          name: "Balanced", badge: "",
          blurb: "A lighter touch for ordinary tasks: low reasoning effort with modest thinking where the model offers it, while still keeping the safety gate and verification loop.",
          effort: "Low", thinking: "Low", turns: "0", tokens: "0", meter: "42%"
        },
        smart: {
          name: "Smart", badge: "default",
          blurb: "The everyday balance: high reasoning effort and extended thinking where the model supports it, with enough extra turns to finish a multi-step job and a guard that refuses to call it done too early.",
          effort: "High", thinking: "High", turns: "14", tokens: "800", meter: "72%"
        },
        max: {
          name: "Max", badge: "",
          blurb: "More room for long, tangled tasks: high reasoning and thinking with up to 20 extra planner turns and 1,200 tokens of headroom for planning and verification.",
          effort: "High", thinking: "High", turns: "20", tokens: "1200", meter: "96%"
        }
      };
      var nameEl = $("#presetName");
      var blurbEl = $("#presetBlurb");
      var effortEl = $("#presetEffort");
      var thinkingEl = $("#presetThinking");
      var turnsEl = $("#presetTurns");
      var tokensEl = $("#presetTokens");
      var meterEl = $("#intelMeter");

      function select(key) {
        var p = presets[key];
        if (!p) return;
        buttons.forEach(function (b) {
          b.setAttribute("aria-pressed", b.getAttribute("data-preset") === key ? "true" : "false");
        });
        if (nameEl) {
          nameEl.textContent = p.name + " ";
          if (p.badge) {
            var span = doc.createElement("span");
            span.className = "preset-default";
            span.textContent = p.badge;
            nameEl.appendChild(span);
          }
        }
        if (blurbEl) blurbEl.textContent = p.blurb;
        if (effortEl) effortEl.textContent = p.effort;
        if (thinkingEl) thinkingEl.textContent = p.thinking;
        if (turnsEl) turnsEl.textContent = p.turns;
        if (tokensEl) tokensEl.textContent = p.tokens;
        if (meterEl) meterEl.style.setProperty("--val", p.meter);
      }
      buttons.forEach(function (b) {
        on(b, "click", function () { select(b.getAttribute("data-preset")); });
      });
    } catch (e) {}
  })();

  /* ------------------------------------------------------ animated task demo */
  (function demo() {
    try {
      var win = $("#demoWindow");
      if (!win) return;
      var display = $("#calcDisplay");
      var steps = $$("#demoSteps li");
      var cursor = $("#demoCursor");
      var orb = $("#demoOrb");
      var pos = [
        { c: ["17%", "15%"], o: ["13%", "11%"], text: "0" },
        { c: ["52%", "53%"], o: ["47%", "49%"], text: "15 × 7" },
        { c: ["58%", "69%"], o: ["53%", "65%"], text: "15 × 7" },
        { c: ["69%", "82%"], o: ["64%", "78%"], text: "105" },
        { c: ["79%", "63%"], o: ["75%", "59%"], text: "105" }
      ];
      var phases = [
        { from: 0, step: 0 },
        { from: 900, step: 1 },
        { from: 1850, step: 2 },
        { from: 2850, step: 3 },
        { from: 4400, step: 4 }
      ];
      var cycle = 5900;

      function apply(phase) {
        var p = pos[phase];
        if (!p) return;
        if (display) display.textContent = p.text;
        if (cursor) { cursor.style.left = p.c[0]; cursor.style.top = p.c[1]; }
        if (orb) { orb.style.left = p.o[0]; orb.style.top = p.o[1]; }
        steps.forEach(function (li, i) {
          var step = parseInt(li.getAttribute("data-step"), 10);
          li.classList.toggle("done", step < phase);
          li.classList.toggle("active", step === phase);
        });
      }

      function finalState() {
        if (display) display.textContent = "105";
        if (cursor) { cursor.style.left = pos[3].c[0]; cursor.style.top = pos[3].c[1]; }
        if (orb) { orb.style.left = pos[3].o[0]; orb.style.top = pos[3].o[1]; }
        steps.forEach(function (li) { li.classList.add("done"); li.classList.remove("active"); });
      }

      if (reduceMotion) {
        finalState();
        return;
      }

      var visible = true;
      var raf = 0;
      var running = false;
      var start = 0;
      var lastPhase = -1;

      function tick(now) {
        running = false;
        if (!visible || doc.hidden) return;
        if (!start) start = now;
        var t = (now - start) % cycle;
        var phase = 0;
        for (var i = 0; i < phases.length; i++) {
          if (t >= phases[i].from) phase = phases[i].step;
        }
        if (phase !== lastPhase) {
          lastPhase = phase;
          apply(phase);
        }
        ensure();
      }
      function ensure() {
        if (reduceMotion || running || !visible || doc.hidden) return;
        running = true;
        raf = requestAnimationFrame(tick);
      }
      function stop() {
        if (running) { cancelAnimationFrame(raf); running = false; }
      }

      apply(0);
      if ("IntersectionObserver" in window) {
        var io = new IntersectionObserver(function (entries) {
          visible = !!entries[0].isIntersecting;
          if (visible) ensure(); else stop();
        }, { threshold: 0.15 });
        io.observe(win);
      }
      on(doc, "visibilitychange", function () {
        if (doc.hidden) stop(); else { start = 0; ensure(); }
      });
      ensure();
    } catch (e) {}
  })();

  /* ----------------------------------------------- WebGL hero 3D scene */
  (function heroScene() {
    var stage = $("#heroStage");
    var canvas = $("#scene");
    if (!stage || !canvas) return;

    function fallback() {
      stage.classList.add("no-webgl");
      canvas.style.display = "none";
    }

    var gl = null;
    try {
      var opts = { alpha: true, antialias: true, depth: true, premultipliedAlpha: true, powerPreference: "low-power" };
      gl = canvas.getContext("webgl", opts) || canvas.getContext("experimental-webgl", opts);
    } catch (e) {}
    if (!gl) { fallback(); return; }

    /* Vertex and fragment shaders must agree on float precision or linking fails. */
    var fragPrecision = "mediump";
    try {
      var pf = gl.getShaderPrecisionFormat(gl.FRAGMENT_SHADER, gl.HIGH_FLOAT);
      if (pf && pf.precision > 0) fragPrecision = "highp";
    } catch (e) {}
    var PREC = "precision " + fragPrecision + " float;";

    /* ---------- tiny matrix helpers (column-major) ---------- */
    function mul(a, b) {
      var o = new Float32Array(16);
      for (var c = 0; c < 4; c++) {
        for (var r = 0; r < 4; r++) {
          o[c * 4 + r] = a[r] * b[c * 4] + a[4 + r] * b[c * 4 + 1] + a[8 + r] * b[c * 4 + 2] + a[12 + r] * b[c * 4 + 3];
        }
      }
      return o;
    }
    function identity() { return new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]); }
    function translate(x, y, z) { var m = identity(); m[12] = x; m[13] = y; m[14] = z; return m; }
    function rotX(a) {
      var c = Math.cos(a), s = Math.sin(a);
      return new Float32Array([1, 0, 0, 0, 0, c, s, 0, 0, -s, c, 0, 0, 0, 0, 1]);
    }
    function rotY(a) {
      var c = Math.cos(a), s = Math.sin(a);
      return new Float32Array([c, 0, -s, 0, 0, 1, 0, 0, s, 0, c, 0, 0, 0, 0, 1]);
    }
    function rotZ(a) {
      var c = Math.cos(a), s = Math.sin(a);
      return new Float32Array([c, s, 0, 0, -s, c, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]);
    }
    function perspective(fovy, aspect, near, far) {
      var f = 1 / Math.tan(fovy / 2), nf = 1 / (near - far);
      return new Float32Array([f / aspect, 0, 0, 0, 0, f, 0, 0, 0, 0, (far + near) * nf, -1, 0, 0, 2 * far * near * nf, 0]);
    }
    function lookAt(eye, center, up) {
      var zx = eye[0] - center[0], zy = eye[1] - center[1], zz = eye[2] - center[2];
      var zl = Math.sqrt(zx * zx + zy * zy + zz * zz) || 1;
      zx /= zl; zy /= zl; zz /= zl;
      var xx = up[1] * zz - up[2] * zy, xy = up[2] * zx - up[0] * zz, xz = up[0] * zy - up[1] * zx;
      var xl = Math.sqrt(xx * xx + xy * xy + xz * xz) || 1;
      xx /= xl; xy /= xl; xz /= xl;
      var yx = zy * xz - zz * xy, yy = zz * xx - zx * xz, yz = zx * xy - zy * xx;
      return new Float32Array([
        xx, yx, zx, 0,
        xy, yy, zy, 0,
        xz, yz, zz, 0,
        -(xx * eye[0] + xy * eye[1] + xz * eye[2]),
        -(yx * eye[0] + yy * eye[1] + yz * eye[2]),
        -(zx * eye[0] + zy * eye[1] + zz * eye[2]),
        1
      ]);
    }

    /* ---------- shaders ---------- */
    var MESH_VS =
      PREC +
      "attribute vec3 aPos; attribute vec3 aNormal;" +
      "uniform mat4 uProj; uniform mat4 uView; uniform mat4 uModel; uniform float uTime;" +
      "varying vec3 vNormal; varying vec3 vWorld; varying vec3 vLocal;" +
      "void main() {" +
      "  vec3 p = aPos * (1.0 + 0.012 * sin(uTime * 1.25 + aPos.y * 2.3));" +
      "  vec4 world = uModel * vec4(p, 1.0);" +
      "  vWorld = world.xyz; vNormal = mat3(uModel) * aNormal; vLocal = aPos;" +
      "  gl_Position = uProj * uView * world;" +
      "}";
    var MESH_FS =
      PREC +
      "varying vec3 vNormal; varying vec3 vWorld; varying vec3 vLocal;" +
      "uniform vec3 uCamPos; uniform vec3 uColA; uniform vec3 uColB; uniform vec3 uColRim; uniform float uTime;" +
      "void main() {" +
      "  vec3 N = normalize(vNormal);" +
      "  vec3 V = normalize(uCamPos - vWorld);" +
      "  vec3 L1 = normalize(vec3(-0.45, 0.82, 0.72));" +
      "  vec3 L2 = normalize(vec3(0.78, -0.18, 0.45));" +
      "  float d1 = max(dot(N, L1), 0.0);" +
      "  float d2 = max(dot(N, L2), 0.0);" +
      "  float fres = pow(1.0 - max(dot(N, V), 0.0), 2.7);" +
      "  vec3 H = normalize(L1 + V);" +
      "  float spec = pow(max(dot(N, H), 0.0), 52.0);" +
      "  float grad = clamp(vLocal.y * 0.42 + 0.5, 0.0, 1.0);" +
      "  vec3 base = mix(uColA, uColB, grad);" +
      "  vec3 col = base * (0.24 + 0.86 * d1) + uColRim * (0.2 * d2) + uColRim * fres * 1.15;" +
      "  col += vec3(1.0) * spec * 0.72;" +
      "  float band = 1.0 - smoothstep(0.0, 0.06, abs(vLocal.y + 0.08 + 0.04 * sin(uTime * 0.7)));" +
      "  col += uColRim * band * 0.08;" +
      "  gl_FragColor = vec4(col, 1.0);" +
      "}";
    var POINT_VS =
      PREC +
      "attribute vec3 aPos; attribute float aSize; attribute float aPhase;" +
      "uniform mat4 uProj; uniform mat4 uView; uniform mat4 uModel; uniform float uTime; uniform float uDpr;" +
      "varying float vTwinkle;" +
      "void main() {" +
      "  vec3 p = aPos;" +
      "  float sw = uTime * 0.09 + aPhase;" +
      "  p.x += sin(sw) * 0.055; p.y += cos(sw * 0.8) * 0.07;" +
      "  vec4 mv = uView * uModel * vec4(p, 1.0);" +
      "  gl_Position = uProj * mv;" +
      "  float dist = max(0.7, -mv.z);" +
      "  gl_PointSize = aSize * uDpr * (5.4 / dist);" +
      "  vTwinkle = 0.5 + 0.5 * sin(uTime * 1.7 + aPhase * 6.2831);" +
      "}";
    var POINT_FS =
      PREC +
      "uniform vec3 uColor; varying float vTwinkle;" +
      "void main() {" +
      "  float r = length(gl_PointCoord - vec2(0.5));" +
      "  float a = (1.0 - smoothstep(0.04, 0.5, r)) * (0.35 + 0.65 * vTwinkle);" +
      "  if (a < 0.012) discard;" +
      "  gl_FragColor = vec4(uColor, a);" +
      "}";
    var LINE_VS =
      PREC +
      "attribute vec3 aPos; uniform mat4 uProj; uniform mat4 uView; uniform mat4 uModel;" +
      "void main() { gl_Position = uProj * uView * uModel * vec4(aPos, 1.0); }";
    var LINE_FS =
      PREC +
      "uniform vec3 uColor; uniform float uAlpha;" +
      "void main() { gl_FragColor = vec4(uColor, uAlpha); }";

    function compile(type, src) {
      var sh = gl.createShader(type);
      gl.shaderSource(sh, src);
      gl.compileShader(sh);
      if (!gl.getShaderParameter(sh, gl.COMPILE_STATUS)) return null;
      return sh;
    }
    function program(vsSrc, fsSrc) {
      var vs = compile(gl.VERTEX_SHADER, vsSrc), fs = compile(gl.FRAGMENT_SHADER, fsSrc);
      if (!vs || !fs) return null;
      var p = gl.createProgram();
      gl.attachShader(p, vs);
      gl.attachShader(p, fs);
      gl.linkProgram(p);
      gl.deleteShader(vs);
      gl.deleteShader(fs);
      if (!gl.getProgramParameter(p, gl.LINK_STATUS)) return null;
      return p;
    }

    var meshProg, pointProg, lineProg;
    try {
      meshProg = program(MESH_VS, MESH_FS);
      pointProg = program(POINT_VS, POINT_FS);
      lineProg = program(LINE_VS, LINE_FS);
    } catch (e) {}
    if (!meshProg || !pointProg || !lineProg) { fallback(); return; }

    function buf(data, target) {
      var b = gl.createBuffer();
      gl.bindBuffer(target || gl.ARRAY_BUFFER, b);
      gl.bufferData(target || gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
      return b;
    }

    /* ---------- teardrop mesh ---------- */
    function buildDrop() {
      var LAT = 56, LON = 80, SCALE = 1.04;
      var pos = [];
      for (var i = 0; i <= LAT; i++) {
        var th = (i / LAT) * Math.PI;
        var y = Math.cos(th);
        var sr = Math.sin(th);
        var taper = 1 - 0.42 * Math.pow(Math.max(y, 0), 1.25);
        var waist = 1 - 0.10 * Math.exp(-Math.pow((y - 0.28) / 0.30, 2));
        var r = sr * taper * waist;
        var py = (y * 1.22 - 0.04) * SCALE;
        for (var j = 0; j <= LON; j++) {
          var ph = (j / LON) * Math.PI * 2;
          pos.push(r * Math.cos(ph) * 1.06 * SCALE, py, r * Math.sin(ph) * 1.06 * SCALE);
        }
      }
      var idx = [];
      for (var a = 0; a < LAT; a++) {
        for (var b = 0; b < LON; b++) {
          var i0 = a * (LON + 1) + b, i1 = i0 + 1, i2 = i0 + (LON + 1), i3 = i2 + 1;
          idx.push(i0, i1, i2, i1, i3, i2);
        }
      }
      var positions = new Float32Array(pos);
      var normals = new Float32Array(pos.length);
      for (var k = 0; k < idx.length; k += 3) {
        var ia = idx[k] * 3, ib = idx[k + 1] * 3, ic = idx[k + 2] * 3;
        var ax = positions[ia], ay = positions[ia + 1], az = positions[ia + 2];
        var e1x = positions[ib] - ax, e1y = positions[ib + 1] - ay, e1z = positions[ib + 2] - az;
        var e2x = positions[ic] - ax, e2y = positions[ic + 1] - ay, e2z = positions[ic + 2] - az;
        var nx = e1y * e2z - e1z * e2y, ny = e1z * e2x - e1x * e2z, nz = e1x * e2y - e1y * e2x;
        normals[ia] += nx; normals[ia + 1] += ny; normals[ia + 2] += nz;
        normals[ib] += nx; normals[ib + 1] += ny; normals[ib + 2] += nz;
        normals[ic] += nx; normals[ic + 1] += ny; normals[ic + 2] += nz;
      }
      for (var v = 0; v < normals.length; v += 3) {
        var nx2 = normals[v], ny2 = normals[v + 1], nz2 = normals[v + 2];
        var nl = Math.sqrt(nx2 * nx2 + ny2 * ny2 + nz2 * nz2);
        if (nl < 1e-6) { normals[v] = 0; normals[v + 1] = 1; normals[v + 2] = 0; }
        else { normals[v] = nx2 / nl; normals[v + 1] = ny2 / nl; normals[v + 2] = nz2 / nl; }
      }
      return { pos: buf(positions), norm: buf(normals), idx: buf(new Uint16Array(idx), gl.ELEMENT_ARRAY_BUFFER), count: idx.length };
    }

    /* ---------- orbit rings ---------- */
    function circle(radius, segments) {
      var pts = [];
      for (var i = 0; i <= segments; i++) {
        var a = (i / segments) * Math.PI * 2;
        pts.push(Math.cos(a) * radius, 0, Math.sin(a) * radius);
      }
      return new Float32Array(pts);
    }
    var ringBufA = buf(circle(1.72, 96));
    var ringBufB = buf(circle(1.44, 72));

    /* ---------- particles ---------- */
    function rng(seed) {
      var a = seed;
      return function () {
        a |= 0; a = (a + 0x6D2B79F5) | 0;
        var t = Math.imul(a ^ (a >>> 15), 1 | a);
        t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
        return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
      };
    }
    var pPos = [], pSize = [], pPhase = [];
    (function () {
      var rnd = rng(20261226);
      for (var i = 0; i < 150; i++) {
        var rad = 1.5 + Math.pow(rnd(), 0.7) * 1.25;
        var th = rnd() * Math.PI * 2;
        var ph = Math.acos(2 * rnd() - 1);
        var xx = rad * Math.sin(ph) * Math.cos(th);
        var yy = rad * Math.cos(ph) * 0.82;
        var zz = rad * Math.sin(ph) * Math.sin(th);
        pPos.push(xx, yy, zz);
        pSize.push(1.3 + rnd() * 3.4);
        pPhase.push(rnd() * 6.2831);
      }
    })();
    var partPosBuf = buf(new Float32Array(pPos));
    var partSizeBuf = buf(new Float32Array(pSize));
    var partPhaseBuf = buf(new Float32Array(pPhase));
    var partCount = 150;

    var drop = buildDrop();

    /* ---------- locations ---------- */
    function locs(p, attrs, uniforms) {
      var o = { a: {}, u: {} };
      attrs.forEach(function (n) { o.a[n] = gl.getAttribLocation(p, n); });
      uniforms.forEach(function (n) { o.u[n] = gl.getUniformLocation(p, n); });
      return o;
    }
    var meshL = locs(meshProg, ["aPos", "aNormal"], ["uProj", "uView", "uModel", "uTime", "uCamPos", "uColA", "uColB", "uColRim"]);
    var pointL = locs(pointProg, ["aPos", "aSize", "aPhase"], ["uProj", "uView", "uModel", "uTime", "uDpr", "uColor"]);
    var lineL = locs(lineProg, ["aPos"], ["uProj", "uView", "uModel", "uColor", "uAlpha"]);

    function bindAttr(buffer, loc, size) {
      if (loc < 0) return;
      gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
      gl.enableVertexAttribArray(loc);
      gl.vertexAttribPointer(loc, size, gl.FLOAT, false, 0, 0);
    }

    /* ---------- palette ---------- */
    var palette = null;
    function hexColor(cs, name, fallbackRGB) {
      var v = cs.getPropertyValue(name).trim();
      var m = /^#?([0-9a-fA-F]{6})$/.exec(v);
      if (!m) return fallbackRGB;
      var n = parseInt(m[1], 16);
      return [((n >> 16) & 255) / 255, ((n >> 8) & 255) / 255, (n & 255) / 255];
    }
    function readPalette() {
      var cs = getComputedStyle(stage);
      palette = {
        a: hexColor(cs, "--scene-a", [0.27, 0.84, 1]),
        b: hexColor(cs, "--scene-b", [0.42, 0.36, 1]),
        rim: hexColor(cs, "--scene-rim", [0.84, 0.97, 1]),
        ringA: hexColor(cs, "--scene-ring-a", [0.37, 0.88, 1]),
        ringB: hexColor(cs, "--scene-ring-b", [0.65, 0.55, 0.98]),
        particle: hexColor(cs, "--scene-particle", [0.78, 0.93, 1]),
        light: root.getAttribute("data-theme") === "light"
      };
    }
    readPalette();

    /* ---------- sizing ---------- */
    var width = 1, height = 1, dpr = 1, aspect = 1;
    function resize() {
      var r = stage.getBoundingClientRect();
      var w = Math.max(1, r.width), h = Math.max(1, r.height);
      dpr = Math.min(window.devicePixelRatio || 1, 2);
      var pw = Math.round(w * dpr), ph = Math.round(h * dpr);
      if (canvas.width !== pw || canvas.height !== ph) {
        canvas.width = pw;
        canvas.height = ph;
      }
      width = pw; height = ph; aspect = pw / ph;
      gl.viewport(0, 0, pw, ph);
      if (!animate) draw(0);
    }

    /* ---------- pointer ---------- */
    var ptr = { x: 0, y: 0, tx: 0, ty: 0 };
    on(window, "pointermove", function (ev) {
      if (ev.pointerType === "touch") return;
      var w = window.innerWidth || 1, h = window.innerHeight || 1;
      ptr.tx = clamp((ev.clientX / w - 0.5) * 2, -1, 1);
      ptr.ty = clamp((ev.clientY / h - 0.5) * 2, -1, 1);
      if (!animate) draw(0);
    }, { passive: true });

    /* ---------- draw ---------- */
    function draw(time) {
      if (!palette) readPalette();
      var pal = palette;
      var t = reduceMotion ? 0 : time;
      var px = reduceMotion ? 0 : ptr.x;
      var py = reduceMotion ? 0 : ptr.y;
      gl.clearColor(0, 0, 0, 0);
      gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
      gl.enable(gl.DEPTH_TEST);
      gl.depthFunc(gl.LEQUAL);
      gl.disable(gl.CULL_FACE);

      var camZ = 5.8 * Math.max(1, 1.08 / aspect);
      var proj = perspective(40 * Math.PI / 180, aspect, 0.1, 60);
      var cam = [0, 0.12, camZ];
      var view = lookAt(cam, [0, 0, 0], [0, 1, 0]);

      var bob = Math.sin(t * 0.9) * 0.075;
      var ry = t * 0.28 + px * 0.55;
      var rx = -0.12 + py * 0.3;
      var model = mul(translate(0, bob, 0), mul(rotY(ry), mul(rotX(rx), rotZ(-0.07))));

      /* mesh */
      gl.disable(gl.BLEND);
      gl.depthMask(true);
      gl.useProgram(meshProg);
      gl.uniformMatrix4fv(meshL.u.uProj, false, proj);
      gl.uniformMatrix4fv(meshL.u.uView, false, view);
      gl.uniformMatrix4fv(meshL.u.uModel, false, model);
      gl.uniform1f(meshL.u.uTime, t);
      gl.uniform3fv(meshL.u.uCamPos, cam);
      gl.uniform3fv(meshL.u.uColA, pal.a);
      gl.uniform3fv(meshL.u.uColB, pal.b);
      gl.uniform3fv(meshL.u.uColRim, pal.rim);
      bindAttr(drop.pos, meshL.a.aPos, 3);
      bindAttr(drop.norm, meshL.a.aNormal, 3);
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, drop.idx);
      gl.drawElements(gl.TRIANGLES, drop.count, gl.UNSIGNED_SHORT, 0);

      /* rings + particles: depth-tested, no depth writes */
      gl.enable(gl.BLEND);
      if (pal.light) gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
      else gl.blendFunc(gl.SRC_ALPHA, gl.ONE);
      gl.depthMask(false);

      gl.useProgram(lineProg);
      gl.uniformMatrix4fv(lineL.u.uProj, false, proj);
      gl.uniformMatrix4fv(lineL.u.uView, false, view);
      bindAttr(ringBufA, lineL.a.aPos, 3);
      var ringA = mul(rotX(1.08 + py * 0.04), mul(rotZ(0.36), rotY(t * 0.3 + px * 0.25)));
      gl.uniformMatrix4fv(lineL.u.uModel, false, ringA);
      gl.uniform3fv(lineL.u.uColor, pal.ringA);
      gl.uniform1f(lineL.u.uAlpha, pal.light ? 0.34 : 0.5);
      gl.drawArrays(gl.LINE_LOOP, 0, 96);

      bindAttr(ringBufB, lineL.a.aPos, 3);
      var ringB = mul(rotX(-0.94), mul(rotZ(-0.42), rotY(-t * 0.24 + 1.3)));
      gl.uniformMatrix4fv(lineL.u.uModel, false, ringB);
      gl.uniform3fv(lineL.u.uColor, pal.ringB);
      gl.uniform1f(lineL.u.uAlpha, pal.light ? 0.3 : 0.42);
      gl.drawArrays(gl.LINE_LOOP, 0, 72);

      gl.useProgram(pointProg);
      gl.uniformMatrix4fv(pointL.u.uProj, false, proj);
      gl.uniformMatrix4fv(pointL.u.uView, false, view);
      var pModel = mul(rotX(0.1), mul(rotY(-t * 0.05), translate(0, bob * 0.4, 0)));
      gl.uniformMatrix4fv(pointL.u.uModel, false, pModel);
      gl.uniform1f(pointL.u.uTime, t);
      gl.uniform1f(pointL.u.uDpr, dpr);
      gl.uniform3fv(pointL.u.uColor, pal.particle);
      bindAttr(partPosBuf, pointL.a.aPos, 3);
      bindAttr(partSizeBuf, pointL.a.aSize, 1);
      bindAttr(partPhaseBuf, pointL.a.aPhase, 1);
      gl.drawArrays(gl.POINTS, 0, partCount);

      gl.depthMask(true);
      gl.disable(gl.BLEND);
    }

    /* ---------- render loop ---------- */
    var animate = !reduceMotion;
    var visible = true;
    var running = false;
    var raf = 0;
    var t0 = 0;

    function tick(now) {
      running = false;
      if (!visible || doc.hidden) return;
      if (!t0) t0 = now;
      ptr.x += (ptr.tx - ptr.x) * 0.055;
      ptr.y += (ptr.ty - ptr.y) * 0.055;
      draw((now - t0) / 1000);
      ensure();
    }
    function ensure() {
      if (!animate || running || !visible || doc.hidden) return;
      running = true;
      raf = requestAnimationFrame(tick);
    }
    function stop() {
      if (running) { cancelAnimationFrame(raf); running = false; }
    }

    function refresh() {
      readPalette();
      if (!animate) draw(0);
    }
    sceneRefresh = refresh;

    on(canvas, "webglcontextlost", function (ev) {
      try { ev.preventDefault(); } catch (e) {}
      animate = false;
      stop();
      fallback();
    });

    var resizeTimer = 0;
    function queueResize() {
      if (resizeTimer) return;
      resizeTimer = requestAnimationFrame(function () {
        resizeTimer = 0;
        resize();
      });
    }
    on(window, "resize", queueResize);
    if ("ResizeObserver" in window) {
      try { new ResizeObserver(queueResize).observe(stage); } catch (e) {}
    }

    if ("IntersectionObserver" in window) {
      try {
        var io = new IntersectionObserver(function (entries) {
          visible = !!entries[0].isIntersecting;
          if (visible) ensure(); else stop();
        }, { threshold: 0.02 });
        io.observe(stage);
      } catch (e) {}
    }
    on(doc, "visibilitychange", function () {
      if (doc.hidden) stop(); else { t0 = 0; ensure(); }
    });

    resize();
    if (!animate) draw(0);
    ensure();
  })();
})();
