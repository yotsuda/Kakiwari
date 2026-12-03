using System.Net;
using System.Text;

namespace Kakiwari.Render;

/// <summary>
/// The deck as one HTML file that needs nothing else: every slide as SVG with its text outlined (so it
/// shows as laid out on a machine without the faces), and a small viewer: arrows, space or a click to go
/// on, O for the overview, F for full screen, a swipe on a phone, #5 in the address to open slide 5.
/// </summary>
public static class HtmlWriter
{
    /// <summary>An arriving element's group attributes: how it comes in, over which box, when and for how long.</summary>
    private static string Arrival(Layout.Transition.Arrival a, Layout.Motion motion)
    {
        static string F(float v) => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        var p = a.Part;
        var fx = p.Entrance switch
        {
            Layout.Entrance.Rise => "rise",
            Layout.Entrance.WipeUp => "wipe-up",
            Layout.Entrance.WipeRight => "wipe-right",
            Layout.Entrance.WipeDown => "wipe-down",
            Layout.Entrance.Sweep when a.Element is Layout.PolygonElement => "sweep",   // the slice; its label fades
            _ => "fade",
        };
        return $"class=\"in\" data-fx=\"{fx}\" data-box=\"{F(p.X)} {F(p.Y)} {F(p.W)} {F(p.H)}\" data-c=\"{F(p.Cx)} {F(p.Cy)}\" data-a=\"{F(p.From)} {F(p.Degrees)}\" "
            + $"data-delay=\"{a.Delay}\" data-dur=\"{a.Duration}\" data-rise=\"{F(motion.Rise)}\" data-over=\"{(motion.Overshoot ? 1 : 0)}\"";
    }

    public static string Write(Compilation compilation)
    {
        var title = WebUtility.HtmlEncode(compilation.Deck.Title.Length > 0 ? compilation.Deck.Title : "Kakiwari");
        var slides = new StringBuilder();
        foreach (var slide in compilation.Presented)
        {
            // A built slide holds a picture per step; the viewer shows one at a time, the overview the last.
            slides.Append("<section class=\"slide\">");
            if (slide.Steps.Count == 0) slides.Append(SvgRenderer.Render(slide, compilation.Fonts, outlineText: true));
            else for (var k = 0; k < slide.Steps.Count; k++)
            {
                // What comes in on this click, marked for the script to move it as the deck's motion theme says.
                var motion = compilation.Deck.Theme.Motion;
                var wrap = new Dictionary<Layout.Element, string>(ReferenceEqualityComparer.Instance);
                foreach (var a in Layout.Transition.Entering(slide, k, motion)) wrap.TryAdd(a.Element, Arrival(a, motion));
                var svg = SvgRenderer.Render(slide, compilation.Fonts, outlineText: true, step: k, wrap: wrap);
                if (slide.Build == Layout.BuildMode.Focus && k > 0 && motion.Crossfade > 0)
                    svg = svg.Insert(4, $" data-fade=\"{motion.Crossfade}\"");   // after "<svg"
                slides.Append(svg);
            }
            slides.Append("</section>\n");
        }

        return $$"""
            <!DOCTYPE html>
            <html lang="{{WebUtility.HtmlEncode(compilation.Deck.Lang)}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="generator" content="Kakiwari">
            <title>{{title}}</title>
            <style>
              html, body { margin: 0; height: 100%; background: #000; overflow: hidden; font-family: system-ui, sans-serif; }
              #deck { position: fixed; inset: 0; display: grid; place-items: center; }
              .slide { display: none; position: relative; width: min(100vw, calc(100vh * 16 / 9)); aspect-ratio: 16 / 9; }
              .slide svg { position: absolute; inset: 0; width: 100%; height: 100%; display: none; }
              .slide svg.on, .slide svg.under { display: block; }
              body.overview .slide svg { display: none; }
              body.overview .slide svg:last-child { display: block; }
              .slide.on { display: block; }
              #count { position: fixed; right: 16px; bottom: 12px; color: #fff; opacity: 0; font-size: 14px;
                       background: rgba(0,0,0,.5); padding: 4px 10px; border-radius: 12px; transition: opacity .3s; pointer-events: none; }
              #count.show { opacity: .85; }
              #end { position: fixed; inset: 0; background: #000; display: none; z-index: 2; }
              #end.on { display: block; }
              body.overview #end { display: none; }
              body.overview { overflow: auto; }
              body.overview #deck { position: static; display: grid; grid-template-columns: repeat(auto-fill, minmax(320px, 1fr)); gap: 16px; padding: 16px; }
              body.overview .slide { display: block; width: 100%; cursor: pointer; outline: 1px solid #333; }
              body.overview .slide.on { outline: 3px solid #4c9aff; }
            </style>
            </head>
            <body>
            <main id="deck">
            {{slides}}</main>
            <div id="count"></div>
            <div id="end"></div>
            <script>
            (() => {
              const slides = [...document.querySelectorAll('.slide')];
              const count = document.getElementById('count');
              // A slide marked @build has a picture per step: going on shows its next step, then the next slide.
              const steps = slides.map(s => [...s.querySelectorAll('svg')]);
              let i = 0, j = 0, timer = 0;

              // Going on to the next step moves what comes in (marked g.in by the writer, from the deck's motion
              // theme): wiped in from its anchor, swept round a pie, risen into place, or faded; a focus step
              // fades in over the one before. Nothing moves for a reader who asked for less motion.
              const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
              const ns = 'http://www.w3.org/2000/svg';
              // The same timing curves as the viewer (Transition.Ease and Back): CSS cubic Béziers, solved for x by bisection.
              const bezier = (x1, y1, x2, y2) => p => {
                const at = (a, b, t) => 3 * a * (1 - t) * (1 - t) * t + 3 * b * (1 - t) * t * t + t * t * t;
                let lo = 0, hi = 1, t = p;
                for (let n = 0; n < 30; n++) { t = (lo + hi) / 2; if (at(x1, x2, t) < p) lo = t; else hi = t; }
                return at(y1, y2, t);
              };
              const ease = bezier(0.4, 0, 0.2, 1);
              const back = bezier(0.45, 0, 0.3, 1.3);
              let playing = null;
              // The part of the slide a sweep has uncovered: from the angle 'from' through 'deg', clockwise from twelve o'clock.
              function wedge(cx, cy, from, deg) {
                const r = 4000;
                if (deg >= 359.9) return 'M' + (cx - r) + ' ' + (cy - r) + 'h' + 2 * r + 'v' + 2 * r + 'h' + -2 * r + 'z';
                const at = d => ((d - 90) * Math.PI) / 180;
                const [a, b] = [at(from), at(from + deg)];
                return 'M' + cx + ' ' + cy + 'L' + (cx + r * Math.cos(a)) + ' ' + (cy + r * Math.sin(a)) + 'A' + r + ' ' + r + ' 0 ' + (deg > 180 ? 1 : 0) + ' 1 '
                  + (cx + r * Math.cos(b)) + ' ' + (cy + r * Math.sin(b)) + 'Z';
              }
              function settle() {
                if (!playing) return;
                cancelAnimationFrame(playing.frame);
                const { svg, under } = playing;
                svg.querySelectorAll('g.in').forEach(g => { g.removeAttribute('clip-path'); g.removeAttribute('transform'); g.style.opacity = ''; });
                svg.querySelectorAll('clipPath.kw').forEach(c => c.remove());
                svg.style.opacity = '';
                if (under) under.classList.remove('under');
                playing = null;
              }
              function play(svg, under) {
                const fade = Number(svg.dataset.fade || 0);
                const groups = [...svg.querySelectorAll('g.in')];
                if (reduce || (!groups.length && !fade)) return;
                const items = groups.map((g, n) => {
                  const d = g.dataset, [x, y, w, h] = d.box.split(' ').map(Number);
                  const it = { g, fx: d.fx, x: x - 6, y: y - 6, w: w + 12, h: h + 12, delay: +d.delay, dur: +d.dur, rise: +d.rise, over: d.over === '1' };
                  if (d.fx.startsWith('wipe') || d.fx === 'sweep') {
                    const clip = document.createElementNS(ns, 'clipPath');
                    clip.setAttribute('class', 'kw');
                    clip.id = 'kw' + n + Math.random().toString(36).slice(2);
                    it.shape = document.createElementNS(ns, d.fx === 'sweep' ? 'path' : 'rect');
                    clip.appendChild(it.shape);
                    svg.appendChild(clip);
                    g.setAttribute('clip-path', 'url(#' + clip.id + ')');
                    [it.cx, it.cy] = d.c.split(' ').map(Number);
                    [it.from, it.deg] = d.a.split(' ').map(Number);
                  }
                  return it;
                });
                if (fade && under) under.classList.add('under');
                const total = Math.max(fade, ...items.map(it => it.delay + it.dur));
                const t0 = performance.now();
                const rect = (s, x, y, w, h) => { s.setAttribute('x', x); s.setAttribute('y', y); s.setAttribute('width', Math.max(0, w)); s.setAttribute('height', Math.max(0, h)); };
                playing = { svg, under, frame: 0 };
                function frame(now) {
                  const ms = now - t0;
                  for (const it of items) {
                    const p = Math.min(1, Math.max(0, (ms - it.delay) / it.dur)), t = ease(p);
                    if (it.fx === 'fade') it.g.style.opacity = t;
                    else if (it.fx === 'rise') { it.g.style.opacity = ease(Math.min(1, p * 1.6)); it.g.setAttribute('transform', 'translate(0 ' + (1 - (it.over ? back(p) : t)) * it.rise + ')'); }
                    else if (it.fx === 'wipe-up') rect(it.shape, it.x, it.y + it.h * (1 - t), it.w, it.h * t);
                    else if (it.fx === 'wipe-right') rect(it.shape, it.x, it.y, it.w * t, it.h);
                    else if (it.fx === 'wipe-down') rect(it.shape, it.x, it.y, it.w, it.h * t);
                    else if (it.fx === 'sweep') it.shape.setAttribute('d', wedge(it.cx, it.cy, it.from, it.deg * t));
                  }
                  if (fade) svg.style.opacity = ease(Math.min(1, ms / fade));
                  if (ms < total) playing.frame = requestAnimationFrame(frame); else settle();
                }
                frame(t0);
                playing.frame = requestAnimationFrame(frame);
              }

              // Gone on past the last slide: a black screen; going back shows the last slide again.
              const end = document.getElementById('end');
              let ended = false;
              function finish(on) { ended = on; end.classList.toggle('on', on); }

              function show(n, from, step) {
                settle();
                finish(false);
                const onward = from === 'next' && n === i && (step ?? 0) === j + 1;
                i = Math.max(0, Math.min(slides.length - 1, n));
                j = Math.max(0, Math.min(steps[i].length - 1, step ?? 0));
                slides.forEach((s, k) => s.classList.toggle('on', k === i));
                steps[i].forEach((g, k) => g.classList.toggle('on', k === j));
                if (onward) play(steps[i][j], steps[i][j - 1]);
                if (from !== 'hash') history.replaceState(null, '', '#' + (i + 1));
                count.textContent = (i + 1) + ' / ' + slides.length + (steps[i].length > 1 ? '  ·  ' + (j + 1) + ' / ' + steps[i].length : '');
                count.classList.add('show');
                clearTimeout(timer);
                timer = setTimeout(() => count.classList.remove('show'), 1200);
                if (document.body.classList.contains('overview')) slides[i].scrollIntoView({ block: 'nearest' });
              }
              function next() { if (ended) return; j + 1 < steps[i].length ? show(i, 'next', j + 1) : i + 1 < slides.length ? show(i + 1) : finish(true); }
              function prev() { if (ended) { finish(false); return; } j > 0 ? show(i, 'step', j - 1) : i > 0 && show(i - 1, null, steps[i - 1].length - 1); }
              function fromHash() { const n = parseInt(location.hash.slice(1), 10); return isNaN(n) ? 0 : n - 1; }
              document.addEventListener('keydown', e => {
                if (e.key === 'ArrowRight' || e.key === 'ArrowDown' || e.key === ' ' || e.key === 'PageDown' || e.key === 'Enter') next();
                else if (e.key === 'ArrowLeft' || e.key === 'ArrowUp' || e.key === 'PageUp' || e.key === 'Backspace') prev();
                else if (e.key === 'Home') show(0);
                else if (e.key === 'End') show(slides.length - 1, null, 1e9);
                else if (e.key === 'o' || e.key === 'O' || e.key === 'Escape') document.body.classList.toggle('overview', e.key === 'Escape' ? false : undefined);
                else if (e.key === 'f' || e.key === 'F') document.fullscreenElement ? document.exitFullscreen() : document.documentElement.requestFullscreen();
                else return;
                e.preventDefault();
              });
              slides.forEach((s, k) => s.addEventListener('click', e => {
                if (document.body.classList.contains('overview')) { document.body.classList.remove('overview'); show(k); return; }
                const r = s.getBoundingClientRect();
                e.clientX > r.left + r.width / 3 ? next() : prev();
              }));
              let x0 = null;
              document.addEventListener('touchstart', e => { x0 = e.touches[0].clientX; }, { passive: true });
              document.addEventListener('touchend', e => {
                if (x0 === null) return;
                const dx = e.changedTouches[0].clientX - x0;
                if (Math.abs(dx) > 40) dx < 0 ? next() : prev();
                x0 = null;
              });
              window.addEventListener('hashchange', () => show(fromHash(), 'hash'));
              show(fromHash(), 'hash');
            })();
            </script>
            </body>
            </html>
            """;
    }
}
