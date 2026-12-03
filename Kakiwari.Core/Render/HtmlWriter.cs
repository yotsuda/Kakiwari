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
    public static string Write(Compilation compilation)
    {
        var title = WebUtility.HtmlEncode(compilation.Deck.Title.Length > 0 ? compilation.Deck.Title : "Kakiwari");
        var slides = new StringBuilder();
        foreach (var slide in compilation.Slides)
            slides.Append("<section class=\"slide\">").Append(SvgRenderer.Render(slide, compilation.Fonts, outlineText: true)).Append("</section>\n");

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
              .slide { display: none; width: min(100vw, calc(100vh * 16 / 9)); aspect-ratio: 16 / 9; }
              .slide svg { width: 100%; height: 100%; display: block; }
              .slide.on { display: block; }
              #count { position: fixed; right: 16px; bottom: 12px; color: #fff; opacity: 0; font-size: 14px;
                       background: rgba(0,0,0,.5); padding: 4px 10px; border-radius: 12px; transition: opacity .3s; pointer-events: none; }
              #count.show { opacity: .85; }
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
            <script>
            (() => {
              const slides = [...document.querySelectorAll('.slide')];
              const count = document.getElementById('count');
              let i = 0, timer = 0;
              function show(n, from) {
                i = Math.max(0, Math.min(slides.length - 1, n));
                slides.forEach((s, k) => s.classList.toggle('on', k === i));
                if (from !== 'hash') history.replaceState(null, '', '#' + (i + 1));
                count.textContent = (i + 1) + ' / ' + slides.length;
                count.classList.add('show');
                clearTimeout(timer);
                timer = setTimeout(() => count.classList.remove('show'), 1200);
                if (document.body.classList.contains('overview')) slides[i].scrollIntoView({ block: 'nearest' });
              }
              function fromHash() { const n = parseInt(location.hash.slice(1), 10); return isNaN(n) ? 0 : n - 1; }
              document.addEventListener('keydown', e => {
                if (e.key === 'ArrowRight' || e.key === 'ArrowDown' || e.key === ' ' || e.key === 'PageDown' || e.key === 'Enter') show(i + 1);
                else if (e.key === 'ArrowLeft' || e.key === 'ArrowUp' || e.key === 'PageUp' || e.key === 'Backspace') show(i - 1);
                else if (e.key === 'Home') show(0);
                else if (e.key === 'End') show(slides.length - 1);
                else if (e.key === 'o' || e.key === 'O' || e.key === 'Escape') document.body.classList.toggle('overview', e.key === 'Escape' ? false : undefined);
                else if (e.key === 'f' || e.key === 'F') document.fullscreenElement ? document.exitFullscreen() : document.documentElement.requestFullscreen();
                else return;
                e.preventDefault();
              });
              slides.forEach((s, k) => s.addEventListener('click', e => {
                if (document.body.classList.contains('overview')) { document.body.classList.remove('overview'); show(k); return; }
                const r = s.getBoundingClientRect();
                show(e.clientX > r.left + r.width / 3 ? i + 1 : i - 1);
              }));
              let x0 = null;
              document.addEventListener('touchstart', e => { x0 = e.touches[0].clientX; }, { passive: true });
              document.addEventListener('touchend', e => {
                if (x0 === null) return;
                const dx = e.changedTouches[0].clientX - x0;
                if (Math.abs(dx) > 40) show(dx < 0 ? i + 1 : i - 1);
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
