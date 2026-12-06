#!/usr/bin/env python3
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
"""Converts the four controller SVGs (src/Ilmenyx.Desktop/Assets/Controllers/source/) into the C# data files ControllerArt.*.cs.

Offline and dependency-free: run `python3 -I scripts/gen-controller-art.py [source-dir] [output-dir] [preview-dir]`.
Each source element is kept or dropped by id (brand marks, text, colours and the gloss paths are dropped); the kept ones are tagged with a role
(body, plate, part, cap, trigger...) and the part name the Controles page lights up. Group transforms are flattened into one matrix per shape.
Optional preview-dir receives one recoloured SVG per art, for checking the mapping without building the app.
Sources and licenses: docs/controles.md, THIRD-PARTY-NOTICES.md. Each output file carries the license of its source."""
import math, os, re, sys
import xml.etree.ElementTree as ET
NS='{http://www.w3.org/2000/svg}'
def mmul(a,b): # a*b, matrices (a,b,c,d,e,f)
    return (a[0]*b[0]+a[2]*b[1], a[1]*b[0]+a[3]*b[1], a[0]*b[2]+a[2]*b[3], a[1]*b[2]+a[3]*b[3], a[0]*b[4]+a[2]*b[5]+a[4], a[1]*b[4]+a[3]*b[5]+a[5])
I=(1,0,0,1,0,0)
def parse_tf(s):
    m=I
    for name,args in re.findall(r'(\w+)\s*\(([^)]*)\)',s or ''):
        v=[float(x) for x in re.split(r'[ ,]+',args.strip()) if x]
        if name=='matrix': t=tuple(v)
        elif name=='translate': t=(1,0,0,1,v[0],v[1] if len(v)>1 else 0)
        elif name=='scale': t=(v[0],0,0,v[1] if len(v)>1 else v[0],0,0)
        elif name=='rotate':
            a=math.radians(v[0]);c,s_=math.cos(a),math.sin(a);t=(c,s_,-s_,c,0,0)
            if len(v)==3: t=mmul(mmul((1,0,0,1,v[1],v[2]),t),(1,0,0,1,-v[1],-v[2]))
        else: raise ValueError(name)
        m=mmul(m,t)
    return m
def rect_d(x,y,w,h,rx=0,ry=0):
    rx=rx or ry; ry=ry or rx
    if not rx: return f"M{x},{y}h{w}v{h}h{-w}z"
    return f"M{x+rx},{y}h{w-2*rx}a{rx},{ry} 0 0 1 {rx},{ry}v{h-2*ry}a{rx},{ry} 0 0 1 {-rx},{ry}h{-(w-2*rx)}a{rx},{ry} 0 0 1 {-rx},{-ry}v{-(h-2*ry)}a{rx},{ry} 0 0 1 {rx},{-ry}z"
def ell_d(cx,cy,rx,ry):
    return f"M{cx-rx},{cy}a{rx},{ry} 0 1 0 {2*rx},0a{rx},{ry} 0 1 0 {-2*rx},0z"
def iter_shapes(root):
    """yield (id,label,kind,d,matrix,style dict,order) for drawable shapes, matrices flattened from all ancestors."""
    out=[]
    clips={c.get('id'):next(x for x in c.iter() if x.get('d')).get('d') for c in root.iter(NS+'clipPath')} # clipPath id -> path data (no transform assumed)
    def walk(e,m,gid,glabel):
        tag=e.tag.replace(NS,'')
        if tag in('defs','metadata','namedview','clipPath','title','style','text'): return
        a=e.attrib; m=mmul(m,parse_tf(a.get('transform')))
        lab=a.get('{http://www.inkscape.org/namespaces/inkscape}label','')
        if tag in ('g','svg'):
            for c in e: walk(c,m,a.get('id'),lab or glabel)
            return
        f=lambda k,dflt=0:float(a.get(k,dflt))
        if tag=='path': d=a['d']
        elif tag=='rect': d=rect_d(f('x'),f('y'),f('width'),f('height'),f('rx'),f('ry'))
        elif tag=='circle': d=ell_d(f('cx'),f('cy'),f('r'),f('r'))
        elif tag=='ellipse': d=ell_d(f('cx'),f('cy'),f('rx'),f('ry'))
        else: return
        st=dict(p.split(':',1) for p in (a.get('style') or '').split(';') if ':' in p)
        for k in('fill','stroke','stroke-width','fill-rule'):
            if k in a: st[k]=a[k]
        cp=re.match(r'url\(#([^)]+)\)',a.get('clip-path',''))
        out.append(dict(id=a.get('id'),label=lab,gid=gid,glabel=glabel,d=d,m=m,style=st,clip=clips[cp.group(1)] if cp else None))
    walk(root,I,None,'')
    return out
# --- rough bbox (curves via control points, arcs via exact center) ---
def path_bbox(d,m):
    toks=re.findall(r'[A-Za-z]|-?\d*\.?\d+(?:[eE][-+]?\d+)?',d)
    pts=[];i=0;cmd=None;x=y=sx=sy=0
    def num():
        nonlocal i; v=float(toks[i]); i+=1; return v
    def flag():
        nonlocal i
        t=toks[i]
        if len(t)>1 and t[0] in '01' and not t.startswith(('0.','1.')) and t[1] != '.': # packed flags
            toks[i]=t[1:]; return int(t[0])
        i+=1; return int(float(t))
    while i<len(toks):
        if re.match('[A-Za-z]',toks[i]): cmd=toks[i]; i+=1
        rel=cmd.islower(); c=cmd.upper()
        if c=='Z': x,y=sx,sy; continue
        if c=='M': nx,ny=num(),num(); x,y=(x+nx,y+ny) if rel else (nx,ny); sx,sy=x,y; pts.append((x,y)); cmd='l' if rel else 'L'
        elif c=='L': nx,ny=num(),num(); x,y=(x+nx,y+ny) if rel else (nx,ny); pts.append((x,y))
        elif c=='H': v=num(); x=x+v if rel else v; pts.append((x,y))
        elif c=='V': v=num(); y=y+v if rel else v; pts.append((x,y))
        elif c=='C':
            v=[num() for _ in range(6)]
            for k in(0,2,4): pts.append(((x if rel else 0)+v[k],(y if rel else 0)+v[k+1]))
            x,y=pts[-1]
        elif c in'SQ':
            v=[num() for _ in range(4)]
            for k in(0,2): pts.append(((x if rel else 0)+v[k],(y if rel else 0)+v[k+1]))
            x,y=pts[-1]
        elif c=='A':
            rx,ry=num(),num();num();fa=flag();fs=flag();nx,ny=num(),num()
            if rel: nx+=x;ny+=y
            # approximate: for near-circles use center via standard formula (rotation ignored)
            dx,dy=(x-nx)/2,(y-ny)/2
            rx,ry=abs(rx),abs(ry); lam=(dx/rx)**2+(dy/ry)**2
            if lam>1: rx*=math.sqrt(lam);ry*=math.sqrt(lam)
            num_=max(0,(rx*ry)**2-(rx*dy)**2-(ry*dx)**2); den=(rx*dy)**2+(ry*dx)**2
            co=math.sqrt(num_/den) if den else 0
            if fa==fs: co=-co
            cx_=co*rx*dy/ry; cy_=-co*ry*dx/rx
            cx=cx_+(x+nx)/2; cy=cy_+(y+ny)/2
            a1=math.atan2((dy-cy_)/ry,(dx-cx_)/rx); a2=math.atan2((-dy-cy_)/ry,(-dx-cx_)/rx)
            da=a2-a1
            if fs and da<0: da+=2*math.pi
            if not fs and da>0: da-=2*math.pi
            for k in range(0,33):
                t=a1+da*k/32; pts.append((cx+rx*math.cos(t),cy+ry*math.sin(t)))
            x,y=nx,ny
        else: raise ValueError(c)
    P=[(m[0]*px+m[2]*py+m[4],m[1]*px+m[3]*py+m[5]) for px,py in pts]
    xs=[p[0] for p in P];ys=[p[1] for p in P]
    return min(xs),min(ys),max(xs),max(ys)

# ---------------------------------------------------------------------------------------------------------------------------------------------
# Mapping: (source id, kind, part). Kinds: body, plate, detail (outline only), part (lights as a button), well (stick base, lights on L3/R3),
# glyphline / glyphfill (symbol on a button, follows it), cap / capdetail (stick top, moves with the axes), trigger (fills with the analog value),
# lightbar (takes the pad's light colour). Order = paint order. ("syn", ...) entries are shapes the sources lack. Anything not listed is dropped.
def wedge(cx, cy, ang, r_in, r_out, half=40):
    a1, a2 = math.radians(ang - half), math.radians(ang + half)
    p = lambda r, a: f"{cx + r * math.cos(a):.2f},{cy + r * math.sin(a):.2f}"
    return f"M{p(r_in, a1)}L{p(r_out, a1)}A{r_out},{r_out} 0 0 1 {p(r_out, a2)}L{p(r_in, a2)}A{r_in},{r_in} 0 0 0 {p(r_in, a1)}Z"

def syn(kind, part, d, m=I): return ("syn", kind, part, d, m)

XBOX_DPAD = (266.5, 241.5)
XBOX = dict(file="Xbox360_gamepad.svg", out="Xbox360", name="Xbox360", box=(0, -44, 751, 581), stroke=2.2, travel=9, labels={"South": "A", "East": "B", "West": "X", "North": "Y"}, shapes=[
    ("path3352", "part", "L1"), ("path3365", "part", "R1"),
    syn("trigger", "L2", rect_d(100, -42, 128, 34, 14, 14)), syn("trigger", "R2", rect_d(524, -42, 128, 34, 14, 14)),
    ("path3354", "body", ""), ("path3191", "plate", ""),
    ("path3337", "plate", ""), ("path3339", "plate", ""), ("path3335", "plate", ""), ("path3341", "plate", ""), ("path3348", "plate", ""), ("path3350", "plate", ""),
    ("path3249", "plate", ""), ("path3253", "detail", ""), ("path3320", "detail", ""),
    *[syn("part", n, wedge(*XBOX_DPAD, a, 14, 54)) for n, a in (("DPadRight", 0), ("DPadDown", 90), ("DPadLeft", 180), ("DPadUp", 270))],
    ("rect3298", "part", "Select"), ("path3300", "glyphfill", "Select"), ("rect3288", "part", "Start"), ("path3290", "glyphfill", "Start"),
    ("path3304", "part", "Guide"), ("path3302", "part", "Guide"), ("path3310", "plate", ""),
    ("path3235", "well", "L3"), ("path3237", "cap", "LeftStick"), ("path3241", "capdetail", "LeftStick"), ("path3243", "capdetail", "LeftStick"), ("path3245", "capdetail", "LeftStick"), ("path3247", "capdetail", "LeftStick"),
    ("path3196", "well", "R3"), ("path3198", "cap", "RightStick"), ("path3200", "capdetail", "RightStick"), ("path3202", "capdetail", "RightStick"), ("path3210", "capdetail", "RightStick"), ("path3212", "capdetail", "RightStick"),
    ("path3403", "plate", ""), ("path3405", "plate", ""), ("path3407", "plate", ""), ("path3409", "plate", ""),
    ("path3367", "part", "West"), ("path3369", "part", "East"), ("path3371", "part", "North"), ("path3373", "part", "South"),
])

DS4 = dict(file="Dualshock_4_Layout.svg", out="DualShock4", name="DualShock4", box=(0, 0, 600, 400), stroke=1.8, travel=14, shapes=[
    ("rect4250", "part", "L1"), ("rect4250-9", "part", "R1"),
    syn("trigger", "L2", rect_d(103, 3, 62, 21, 9, 9)), syn("trigger", "R2", rect_d(435, 3, 62, 21, 9, 9)),
    ("rect4272-5-1-3", "body", ""), ("rect4272-5-1-3-6", "detail", ""),
    ("rect3842-7", "plate", ""), ("rect3842", "plate", ""),
    syn("lightbar", "", rect_d(224, 152, 152, 5, 2.5, 2.5)),
    ("path4166-3", "plate", ""), ("path3190", "detail", ""),
    ("rect3996", "glyphline", "DPadUp"), ("rect3996-2", "glyphline", "DPadDown"), ("rect3996-3", "glyphline", "DPadRight"), ("rect3996-7", "glyphline", "DPadLeft"),
    ("rect4086-6", "part", "DPadUp"), ("rect4086", "part", "DPadDown"), ("rect4086-1", "part", "DPadRight"), ("rect4086-17", "part", "DPadLeft"),
    ("path4166", "plate", ""),
    ("path3038", "part", "North"), ("path3038-1", "part", "South"), ("path3038-4", "part", "West"), ("path3038-6", "part", "East"),
    ("rect4554-1", "glyphline", "North"), ("path4532", "glyphline", "South"), ("path4532-0", "glyphline", "South"), ("rect4554", "glyphline", "West"), ("path4552", "glyphline", "East"),
    ("path4295-0-7", "well", "L3"), ("path4166-3-4-1-0-22", "cap", "LeftStick"), ("path4166-3-4-13-7", "capdetail", "LeftStick"), ("path4031-4", "capdetail", "LeftStick"), ("path4031-3", "capdetail", "LeftStick"), ("path4031", "capdetail", "LeftStick"),
    ("path4295-0-7-4", "well", "R3"), ("path4166-3-4-1-0-22-4", "cap", "RightStick"), ("path4166-3-4-13-7-1", "capdetail", "RightStick"), ("path4031-4-7", "capdetail", "RightStick"), ("path4031-3-2", "capdetail", "RightStick"), ("path4031-7", "capdetail", "RightStick"),
    ("path2995", "part", "Select"), ("path2995-7", "part", "Start"), ("path3840", "part", "Guide"),
    *[(f"path3864{s}", "detail", "") for s in ("", "-4", "-1", "-43", "-9", "-8", "-80", "-87", "-7", "-73", "-49", "-6")],
])

DS5 = dict(file="Controle_PS5.svg", out="DualSense", name="DualSense", box=(-4, -4, 1010, 796), stroke=3.2, travel=20, shapes=[
    ("path23453", "body", ""), ("path23691", "body", ""), ("path2575", "body", ""), ("path4128", "body", ""),
    ("path17957", "plate", ""), ("path19259", "well", "L3"), ("circle19789", "well", "R3"),
    ("path17517", "detail", ""), ("path17599", "detail", ""), ("path17047", "detail", ""), ("path17683", "detail", ""), ("path17093", "detail", ""), ("path17681", "detail", ""),
    ("path9262", "lightbar", ""), ("path6056", "plate", ""), ("rect21794", "plate", ""),
    syn("part", "Guide", ell_d(499, 447, 26, 26)),
    ("circle5593", "part", "South"), ("path2318", "glyphline", "South"), ("path2320", "glyphline", "South"), ("path2236", "glyphline", "South"), ("path2322", "glyphline", "South"),
    ("circle5476", "part", "East"), ("path1692", "glyphline", "East"),
    ("path4751", "part", "West"), ("rect2069", "glyphline", "West"),
    ("circle5303", "part", "North"), ("path1027", "glyphline", "North"),
    ("path10702", "part", "DPadUp"), ("path10704", "glyphfill", "DPadUp"), ("path10868", "part", "DPadDown"), ("path10870", "glyphfill", "DPadDown"),
    ("path10427", "part", "DPadLeft"), ("path10429", "glyphfill", "DPadLeft"), ("path9484", "part", "DPadRight"), ("path10194", "glyphfill", "DPadRight"),
    ("path16609", "part", "Start"), ("circle16059", "part", "Select"),
    ("path24614", "part", "L1"), ("path24977", "part", "L1"), ("path25607", "part", "R1"), ("path26050", "part", "R1"),
    ("path26935", "trigger", "L2"), ("path27065", "plate", ""), ("path57193", "trigger", "R2"), ("path57195", "plate", ""),
    ("path1657", "cap", "LeftStick"), ("path1659", "capdetail", "LeftStick"), ("circle1665", "capdetail", "LeftStick"),
    ("path4", "cap", "RightStick"), ("path6", "capdetail", "RightStick"), ("circle12", "capdetail", "RightStick"),
])


# Pro Controller: unlike the three above, the source SVG already carries the final dark colours, so each shape keeps its fill/stroke (ArtStyle) and only
# gets the part it lights up and the lit colour. Groups by source id; order = paint order of the SVG (the ZL/ZR outline stays on top of the fill).
PRO = dict(file="ProController.svg", out="ProController", name="ProController", box=(0, 0, 719, 512), stroke=1.5, travel=17)
LIT, MID, ICON = "#f3f4f7", "#dfe3ea", "#141821"
PRO_PART = dict(btn_x="North", btn_y="West", btn_a="East", btn_b="South", letter_x="North", letter_y="West", letter_a="East", letter_b="South",
                dpad_up="DPadUp", dpad_down="DPadDown", dpad_left="DPadLeft", dpad_right="DPadRight", btn_home="Guide", btn_minus="Select", btn_plus="Start",
                bumper_l="L1", bumper_r="R1", stick_l_well="L3", stick_r_well="R3", stick_l_cap="LeftStick", stick_r_cap="RightStick", trigger_zl="L2", trigger_zr="R2")
def pro_lit(g, i, fill):
    """Lit colour of path i (fill colour fill) in source group g, or None when it keeps its colour."""
    if g not in PRO_PART or fill == "none": return None
    if g.startswith("btn_") and g in ("btn_x", "btn_y", "btn_a", "btn_b") or g.startswith(("dpad_", "bumper_")): return LIT
    if g.startswith("letter_"): return ICON if fill == "#c9cfdd" else LIT
    if g.startswith("trigger_"): return MID
    if g.startswith("stick_") and g.endswith("_well"): return "#8b93a7"
    if g.startswith("stick_"): return MID if fill == "#232836" else LIT if fill == "#2f3646" else None
    if g == "btn_home": return None if i == 0 else ICON if fill == "#8b93a7" else LIT
    return ICON if fill == "#8b93a7" else LIT if fill == "#2f3646" else None # minus, plus (the #3d4456 ring stays)

def build_pro(srcdir):
    root = ET.parse(os.path.join(srcdir, PRO["file"])).getroot()
    out, idx = [], {}
    for s in iter_shapes(root):
        if s["id"] == "bg": continue
        g = s["gid"] or s["id"]; i = idx[g] = idx.get(g, -1) + 1
        st = s["style"]; fill = st.get("fill", "none"); stroke = st.get("stroke")
        lit = pro_lit(g, i, fill)
        kind = "cap" if g.startswith("stick_") and g.endswith("_cap") else "colored"
        d = ("F0 " if st.get("fill-rule") == "evenodd" else "") + s["d"]
        style = (None if fill == "none" else fill, stroke, float(st.get("stroke-width", 0)) if stroke else 0, lit)
        out.append((kind, PRO_PART.get(g, "") if lit or kind == "cap" else "", d, s["m"], style, "paddles" if g.startswith("paddle_") else None))
    # One continuous outer silhouette (shell + face + grips are a single path): a lighter fill and a contrasting stroke so the grips read on the card.
    k, p0, d0, m0, (f0, _, _, l0), g0 = out[0]
    out[0] = (k, p0, d0, m0, ("#2c3242", "#5a6580", 2.0, l0), g0)
    return out

def pro_cs(shapes, spec=None, source=None):
    spec = spec or PRO; x0, y0, x1, y1 = spec["box"]
    source = source or "traçado a partir de imagem base gerada com IA pelo mantenedor e ajustada no GIMP, depois traçada; ZL/ZR, GL/GR e ícone Home desenhados pelo mantenedor."
    L = ["// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0", "// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)",
         f"// Source: {source}",
         f"// Original in Assets/Controllers/source/{spec['file']}. Generated file: edit the generator, not this.",
         "namespace Ilmenyx.Desktop;", "", "internal static partial class ControllerArt", "{",
         f"    public static readonly ArtSpec {spec['name']} = new(\"{spec['name']}\", {fmt(x0)}, {fmt(y0)}, {fmt(x1 - x0)}, {fmt(y1 - y0)}, {fmt(spec['stroke'])}, {fmt(spec['travel'])},", "    ["]
    q = lambda v: "null" if v is None else f'"{v}"'
    for kind, part, d, m, (fill, stroke, sw, lit, *ls), group, *clip in shapes:
        mm = "null" if m == I else "[" + ", ".join(fmt(v) for v in m) + "]"
        extra = (", " + q(ls[0])) if ls and ls[0] else ""
        L.append(f"        new(ArtKind.{CS_KIND[kind]}, \"{part}\", \"{d.strip()}\", {mm}, new({q(fill)}, {q(stroke)}, {fmt(sw)}, {q(lit)}{extra}){', ' + chr(34) + group + chr(34) if group else ''}{', Clip: ' + q(clip[0].strip()) if clip and clip[0] else ''}),")
    L += ["    ]);", "}", ""]
    return "\n".join(L)

# Xbox One / Series: same idea as the Pro Controller (own colours in the source SVG), plus the analog trigger fill (a "trigger_fill" shape per trigger,
# painted with a gradient by the app), letters/glyphs drawn as strokes (ArtStyle.LitStroke) and the bumper separators clipped to the bumpers.
XS = dict(file="XboxSeries.svg", out="XboxSeries", name="XboxSeries", box=(110, 215, 914, 835), stroke=1.5, travel=14)
XS_PART = dict(bumper_l="L1", bumper_r="R1", stick_l_well="L3", stick_r_well="R3", stick_l_cap="LeftStick", stick_r_cap="RightStick",
               btn_view="Select", btn_menu="Start", btn_guide="Guide", btn_a="South", btn_b="East", btn_x="West", btn_y="North",
               dpad_up="DPadUp", dpad_down="DPadDown", dpad_left="DPadLeft", dpad_right="DPadRight")
def build_xs(srcdir):
    root = ET.parse(os.path.join(srcdir, XS["file"])).getroot()
    out = []
    for s in iter_shapes(root):
        if s["id"] == "bg": continue
        g = s["gid"] or s["id"]; i = s["id"] or ""
        st = s["style"]; fill = st.get("fill", "none"); stroke = st.get("stroke")
        part = XS_PART.get(i) or XS_PART.get(g, ""); lit = lit_stroke = None; kind = "colored"
        if g in ("trigger_lt", "trigger_rt"):
            if i == "trigger_fill": kind, part, lit = "trigger", "L2" if g == "trigger_lt" else "R2", MID
            else: part = ""
        elif g.startswith("bumper_") and not g.endswith("_sep"): lit = LIT
        elif g.startswith("stick_") and g.endswith("_well"): lit = "#8b93a7" if i.startswith("fl_") else None
        elif g.startswith("stick_"): kind = "cap" if part else "colored" # the cap only follows the axes: it keeps its colours
        elif i.startswith("dpad_") and i != "dpad_mid": part = XS_PART[i]; lit = LIT
        elif i.startswith("dpad_"): part = ""
        elif g in ("btn_view", "btn_menu"):
            if i.startswith("bf_"): lit = LIT
            elif i == "" and stroke: lit_stroke = ICON
        elif g == "btn_guide":
            if i.startswith("bf_"): lit = LIT
            elif i == "" and stroke: lit_stroke = "#8b93a7"
            elif i == "": lit = "#c9cfdd"
        elif g in ("btn_a", "btn_b", "btn_x", "btn_y"):
            if i.startswith("bf_"): lit = LIT
            elif i.startswith("letter_"): lit_stroke = ICON
        if g == "btn_share": part = ""
        if not (lit or lit_stroke or kind in ("cap", "trigger")): part = ""
        d = ("F0 " if st.get("fill-rule") == "evenodd" else "") + s["d"]
        style = (None if fill == "none" else fill, stroke, float(st.get("stroke-width", 0)) if stroke else 0, lit, lit_stroke)
        out.append((kind, part, d, s["m"], style, None, s["clip"]))
    return out

KINDS = ["body", "plate", "detail", "part", "well", "glyphline", "glyphfill", "cap", "capdetail", "trigger", "lightbar", "colored"]
CS_KIND = {k: k.capitalize() for k in KINDS}
PREVIEW = dict(body="#191B22", plate="#22242B", detail="none", part="#2C2E35", well="#12141A", glyphline="none", glyphfill="#B8B8C0", cap="#B8B8C0", capdetail="none", trigger="#2C2E35", lightbar="#3060FF", colored="none")

def build(spec, srcdir):
    root = ET.parse(os.path.join(srcdir, spec["file"])).getroot()
    by_id = {s["id"]: s for s in iter_shapes(root)}
    out = []
    for e in spec["shapes"]:
        if e[0] == "syn": _, kind, part, d, m = e
        else:
            s = by_id[e[0]]; kind, part, d, m = e[1], e[2], s["d"], s["m"]
        out.append((kind, part, d, m))
    return out

def fmt(v): return f"{v:.5g}"
HEADERS = {
    "Xbox360": ("CC0-1.0", "Grumbel (Open Clip Art Library), Wikimedia Commons File:Xbox360_gamepad.svg, CC0 1.0 (public domain dedication)"),
    "DualShock4": ("CC-BY-3.0", "Tokyoship, Wikimedia Commons File:Dualshock_4_Layout.svg, CC BY 3.0 Unported (https://creativecommons.org/licenses/by/3.0/)"),
    "DualSense": ("CC-BY-NC-SA-4.0", "Robin Christopher Ladiges (https://rcl.blackpinguin.de/), \"PS5 DualSense Controller\" (2024), CC BY-NC-SA 4.0 (https://creativecommons.org/licenses/by-nc-sa/4.0/)"),
}
COPY = {"Xbox360": "Grumbel (Open Clip Art Library)", "DualShock4": "Tokyoship", "DualSense": "Robin Christopher Ladiges"}

def emit_cs(spec, shapes):
    lic, src = HEADERS[spec["out"]]
    x0, y0, x1, y1 = spec["box"]
    L = [f"// SPDX-License-Identifier: {lic}", f"// SPDX-FileCopyrightText: {COPY[spec['out']]}",
         "// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology) (modified: converted from SVG to path data by scripts/gen-controller-art.py, recoloured by the app, brand marks, text and gloss removed)",
         f"// Source: {src}. Original in Assets/Controllers/source/. Generated file: edit the generator, not this.",
         "namespace Ilmenyx.Desktop;", "", "internal static partial class ControllerArt", "{",
         f"    public static readonly ArtSpec {spec['name']} = new(\"{spec['name']}\", {fmt(x0)}, {fmt(y0)}, {fmt(x1 - x0)}, {fmt(y1 - y0)}, {fmt(spec['stroke'])}, {fmt(spec['travel'])},", "    ["]
    for kind, part, d, m in shapes:
        mm = "null" if m == I else "[" + ", ".join(fmt(v) for v in m) + "]"
        L.append(f"        new(ArtKind.{CS_KIND[kind]}, \"{part}\", \"{d.strip()}\", {mm}),")
    labels = ""
    if spec.get("labels"): # letters on the face buttons, centred on each button's bounding box (drawn as text by the app)
        items = []
        for part, text in spec["labels"].items():
            kind, _, d, m = next(sh for sh in shapes if sh[0] == "part" and sh[1] == part)
            bx0, by0, bx1, by1 = path_bbox(d, m)
            items.append(f'new("{part}", "{text}", {fmt((bx0 + bx1) / 2)}, {fmt((by0 + by1) / 2)}, {fmt(min(bx1 - bx0, by1 - by0) * 0.56)})')
        labels = "\n    , [" + ", ".join(items) + "]"
    L += ["    ]" + labels + ");", "}", ""]
    return "\n".join(L)

def emit_preview(spec, shapes):
    x0, y0, x1, y1 = spec["box"]
    L = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="{x0} {y0} {x1 - x0} {y1 - y0}" width="900"><rect x="{x0}" y="{y0}" width="{x1 - x0}" height="{y1 - y0}" fill="#15171D"/>']
    for kind, part, d, m in shapes:
        stroke = "#8a8d98" if kind in ("detail", "capdetail", "glyphline") else "#3a3d46"
        fill = PREVIEW[kind]
        if kind == "glyphline": stroke = "#B8B8C0"
        L.append(f'<path d="{d}" transform="matrix({",".join(fmt(v) for v in m)})" fill="{fill}" stroke="{stroke}" stroke-width="{spec["stroke"]}"/>')
    return "\n".join(L) + "\n</svg>\n"

def main():
    here = os.path.dirname(os.path.abspath(__file__))
    src = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, "..", "src", "Ilmenyx.Desktop", "Assets", "Controllers", "source")
    out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(here, "..", "src", "Ilmenyx.Desktop")
    prev = sys.argv[3] if len(sys.argv) > 3 else None
    for spec in (XBOX, DS4, DS5):
        shapes = build(spec, src)
        with open(os.path.join(out, f"ControllerArt.{spec['out']}.cs"), "w", encoding="utf-8") as f: f.write(emit_cs(spec, shapes))
        if prev:
            os.makedirs(prev, exist_ok=True)
            with open(os.path.join(prev, spec["out"] + ".svg"), "w", encoding="utf-8") as f: f.write(emit_preview(spec, shapes))
        print(spec["out"], len(shapes), "shapes")
    shapes = build_pro(src)
    with open(os.path.join(out, "ControllerArt.ProController.cs"), "w", encoding="utf-8") as f: f.write(pro_cs(shapes))
    print("ProController", len(shapes), "shapes")
    shapes = build_xs(src)
    with open(os.path.join(out, "ControllerArt.XboxSeries.cs"), "w", encoding="utf-8") as f:
        f.write(pro_cs(shapes, XS, "traçado a partir de imagem base gerada com IA pelo mantenedor; gatilhos, letras, botões Ver/Menu/Compartilhar e Guia (sem logotipo) desenhados pelo mantenedor."))
    print("XboxSeries", len(shapes), "shapes")

if __name__ == "__main__": main()
