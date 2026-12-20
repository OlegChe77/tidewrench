# Builds Fonts/TidewrenchIcons.ttf: a fallback for "Segoe MDL2 Assets", which Windows 7 and 8.1 do not have.
# The same codepoints as MDL2 are mapped to similar icons from Fluent UI System Icons (MIT, Microsoft).
# Usage: python tools/make_icon_font.py <FluentSystemIcons-Regular.ttf> Fonts/TidewrenchIcons.ttf
# Source font: https://github.com/microsoft/fluentui-system-icons/tree/main/fonts
# When a new MDL2 codepoint is used in the UI, add it to MAP and rebuild.
import sys
from fontTools.ttLib import TTFont
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.boundsPen import BoundsPen

MAP = {
    0xE70D: 'chevron_down', 0xE70E: 'chevron_up', 0xE711: 'dismiss', 0xE71D: 'text_bullet_list_ltr',
    0xE721: 'search', 0xE72C: 'arrow_clockwise', 0xE73E: 'checkmark', 0xE74A: 'arrow_up',
    0xE74D: 'delete', 0xE767: 'speaker_2', 0xE768: 'play', 0xE777: 'arrow_counterclockwise',
    0xE783: 'error_circle', 0xE7A7: 'arrow_undo', 0xE7B8: 'archive', 0xE7BA: 'warning',
    0xE7E8: 'power', 0xE7EF: 'shield', 0xE7F4: 'desktop', 0xE81C: 'history',
    0xE81E: 'layer', 0xE839: 'desktop_signal', 0xE896: 'arrow_download', 0xE8A5: 'document',
    0xE8A7: 'open', 0xE8C8: 'copy', 0xE8EC: 'tag', 0xE945: 'flash',
    0xE946: 'info', 0xE950: 'developer_board', 0xE95E: 'heart_pulse', 0xE964: 'ram',
    0xE9A6: 'scan', 0xE9CA: 'temperature', 0xE9F5: 'settings_cog_multiple', 0xEB51: 'heart',
    0xEBA0: 'battery_10', 0xED25: 'folder_open', 0xEDA2: 'hard_drive',
}
EM = 2048
SCALE = EM / 500.0          # the 20 px grid of Fluent (500 units) fills the MDL2 em

def main(src, dst):
    f = TTFont(src)
    gs = f.getGlyphSet()
    order = ['.notdef']
    glyphs = {'.notdef': TTGlyphPen(None).glyph()}
    cmap, metrics = {}, {'.notdef': (EM, 0)}
    for cp, name in sorted(MAP.items()):
        g = gs['ic_fluent_%s_20_regular' % name]
        b = BoundsPen(gs); g.draw(b)
        x0, y0, x1, y1 = b.bounds
        dx = (EM - (x1 - x0) * SCALE) / 2 - x0 * SCALE
        dy = (EM - (y1 - y0) * SCALE) / 2 - y0 * SCALE
        pen = TTGlyphPen(None)
        g.draw(TransformPen(pen, (SCALE, 0, 0, SCALE, dx, dy)))
        gn = 'uni%04X' % cp
        order.append(gn); glyphs[gn] = pen.glyph(); cmap[cp] = gn; metrics[gn] = (EM, 0)
    fb = FontBuilder(EM, isTTF=True)
    fb.setupGlyphOrder(order)
    fb.setupCharacterMap(cmap)
    fb.setupGlyf(glyphs)
    for gn in order:
        metrics[gn] = (EM, fb.font['glyf'][gn].xMin if hasattr(fb.font['glyf'][gn], 'xMin') else 0)
    fb.setupHorizontalMetrics(metrics)
    fb.setupHorizontalHeader(ascent=EM, descent=0)
    fb.setupNameTable({'familyName': 'Tidewrench Icons', 'styleName': 'Regular',
                       'copyright': 'Icons: Fluent UI System Icons, Copyright (c) 2020 Microsoft Corporation, MIT License'})
    fb.setupOS2(sTypoAscender=EM, sTypoDescender=0, sTypoLineGap=0, usWinAscent=EM, usWinDescent=0)
    fb.setupPost()
    fb.save(dst)
    print('Done:', dst, len(cmap), 'glyphs')

if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
