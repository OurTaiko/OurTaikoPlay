"""Import the local PyTaikoGreen skin as C# player assets and independent story data.

Run from the OurTaikoPlay root with python3 Documentation/import-yataidon-enso.py SKIN.
The input reader accepts literal tables and references to earlier literal constants.
"""
import argparse
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys

LOOP_POINTS = Path(__file__).resolve().parent.parent / "Tools/audio-loop/loop_points.py"


def copy_sound(source, target):
    """Music the skin keeps as NAME_start.ogg (played once) and NAME.ogg (repeated) becomes one file
    that names its repeating part (Tools/audio-loop); any other sound is copied as it is."""
    lead_in = source.with_name(source.stem + "_start" + source.suffix)
    if lead_in.is_file():
        subprocess.run([sys.executable, str(LOOP_POINTS), "join", str(lead_in), str(source), str(target)], check=True)
    else:
        shutil.copyfile(source, target)


TOKEN = re.compile(r'\s+|--[^\n]*|"(?:\\.|[^"\\])*"|-?\d+(?:\.\d+)?|[A-Za-z_]\w*|[{},;=]')


def read_table(path):
    source = path.read_text()
    if path.stem == "event":
        source = re.sub(r"local function burst[^\n]*\n.*?\nend\n", "", source, flags=re.S)
        source = source.replace('" .. KEY .. "', "#ff8c00")
        source = re.sub(r"burst\((\d+), (\d+), (\d+), (\d+), (\{[^}]*})\)",
                        r"{ at=\1, x=\2, y=\3, size=\4, text=\5 }", source)
    tokens = iter(re.finditer(TOKEN, source))
    offset = 0

    def take():
        nonlocal offset
        for match in tokens:
            if match.start() != offset:
                raise ValueError(f"{path}: unexpected data near {source[offset:offset + 35]!r}")
            offset = match.end()
            token = match[0]
            if not token.isspace() and not token.startswith("--"):
                return token
        if offset != len(source):
            raise ValueError(f"{path}: unexpected data at {offset}")
        return None

    constants = {}
    token = take()

    def consume():
        nonlocal token
        value, token = token, take()
        return value

    def expect(wanted):
        if consume() != wanted:
            raise ValueError(f"{path}: expected {wanted} near {offset}")

    def value(first):
        if first == "{":
            seq, fields = [], {}
            while token != "}":
                item = consume()
                if token == "=":
                    consume()
                    fields[item] = value(consume())
                else:
                    seq.append(value(item))
                if token not in (",", ";"):
                    break
                consume()
            expect("}")
            if seq and fields:
                fields["items"] = seq
            return fields if fields else seq
        if first.startswith('"'):
            return json.loads(first)
        if first in ("true", "false"):
            return first == "true"
        if first in constants:
            return constants[first]
        return float(first) if "." in first else int(first)

    while token == "local":
        consume()
        name = consume()
        expect("=")
        constants[name] = value(consume())
    expect("return")
    data = value(consume())
    if token is not None:
        raise ValueError(f"{path}: trailing code")
    return data


ZONES = ["plains", "forest", "rocky", "rocky_night", "seaside", "undersea",
         "volcano", "lava", "lands_end", "final", "maou"]
MUSIC = {"main": "bgm", "boss": "bgm_boss", **{f"info{i}": f"bgm_info{i}" for i in range(2, 6)},
         "prologue": "bgm_prologue"}
BUBBLES = {
    "don": ("don", 640, 272), "don_r": ("don", 640, 272, 1, 0),
    "amitie": ("amitie", 639, 272), "shout": ("shout", 642, 252),
    "shout_r": ("shout", 650, 270, 49, 16), "shout_amitie": ("shout_amitie", 639, 270),
    "cloud": ("cloud", 591, 265), "cloud_r": ("cloud", 660, 272, 48, 9),
    "cloud_big": ("cloud_big", 621, 251), "cloud_big_r": ("cloud_big", 640, 272, 17, 21),
    "think": ("think", 628, 272), "spike": ("spike", 631, 272),
    "spike_yellow": ("spike_yellow", 631, 272), "cloud_yellow": ("cloud_yellow", 635, 272),
    "wide": ("wide", 639, 272), "wide_r": ("wide", 639, 272, 32, 0),
    "burst": ("burst", 615, 272), "burst_r": ("burst", 615, 272, 0, 0),
    "burst_big": ("burst_big", 609, 264), "burst_big_r": ("burst_big", 609, 264, 0, 0),
    "arrow": ("arrow", 658, 272), "arrow_r": ("arrow", 639, 272, -28, 0),
    "box": ("box", 639, 272), "box_r": ("box", 639, 272, 0, 0),
}
BOSSES = {2: ("ghost_wood", 902, 782), 4: ("basilisk", 902, 285), 6: ("scylla", 902, 285),
          8: ("phoenix", 902, 364), 10: ("dragon_king", 857, 359)}
LEFT = {"normal": "don_normal", "hop": "don_normal", "cheer": "don_cheer",
        "angry": "don_angry", "shock": "don_shock", "katsu": "katsu"}
RIGHT = {"bust", "bust_worried", "joy", "mic", "smile", "spin", "sword", "think", "worried"}


class Importer:
    def __init__(self, skin):
        self.skin = skin
        self.story = skin / "Graphics/song_select/battle_story"
        self.stage = skin / "Graphics/game/battle_stage"
        self.battle = skin / "Graphics/game/enso_battle"
        self.audio = skin / "Sounds/song_select/battle_story"
        self.result = skin / "Graphics/battle_result/board"
        self.textures = {}
        for group in (self.story, self.stage, self.battle, self.result):
            for name, info in json.loads((group / "texture.json").read_text()).items():
                self.textures.setdefault(name, (group / (name + ".png"), info))

    def image(self, key, *, x=None, y=None, dx=0, dy=0, **options):
        path, info = self.textures[key]
        self.pictures[key] = path
        return dict(image=key, x=info.get("x", 0) + dx if x is None else x,
                    y=info.get("y", 0) + dy if y is None else y, center=x is not None, **options)

    def sound(self, name):
        path = self.audio / (name + ".ogg")
        if path.is_file():
            self.sounds[name] = path
            return name
        return ""

    @staticmethod
    def caption(text, x, y, size, **options):
        return dict(text=text, x=x, y=y, size=size, **options)

    def chat(self, scene):
        stage = scene["stage"]
        node = scene.get("node", 1)
        x = [191.5, 373.5, 550.5, 732.5, 904.4][node - 1]
        previous_x = [-165, 191.5, 373.5, 550.5, 732.5][node - 1]
        backdrop = self.image("stage_" + ZONES[stage - 1])
        epilogue = scene.get("epilogue", False)
        shared = [backdrop]
        if not epilogue:
            final = "_final" if stage == 9 else ""
            shared += [self.image("route_path" + final),
                       self.image(f"route_islands_{stage}"),
                       self.image("route_ring", x=x + 7, y=593.5, pulse=0.087),
                       self.image("route_islands_top_" + str(stage))] if stage != 9 else [
                           self.image("route_path" + final), self.image(f"route_islands_{stage}"),
                           self.image("route_ring", x=x + 7, y=593.5, pulse=0.087)]
            shared.append(self.image("route_seal", x=1108, y=557, bob=9))
            for i, nx in enumerate([199.4, 380.1, 560.8, 741.5, 922.4], 1):
                key = f"chat_{stage}_{i}"
                title = self.scenes.get(key, {}).get("title", {"en": f"{stage}-{i}", "ja": f"{stage}-{i}"})
                shared.append(self.caption(title, nx, 660, 18, width=172))
            shared.append(self.image("route_marker" + final, x=x, y=653,
                                     bottom=True, enterX=0 if scene.get("half") == "second" else previous_x - x,
                                     enterY=52, at=100, move=28, showBefore=True))
            shared.append(self.image("route_cursor", x=205.7 + 180.4 * (node - 1), y=483.4, at=135, fade=15))

        pages = []
        right, left = "bust", "normal"
        for index, line in enumerate(scene["lines"]):
            left_old, right_old = left, right
            left, right = line.get("don", left), line.get("amitie", right)
            start = 0 if index or epilogue else 161
            layers = [self.image("talk_band", at=0 if index or epilogue else 135, fade=0 if index else 26)]
            if line.get("card") == "ending":
                layers += [self.image("ending_art", fade=15), self.image("ending_panel", fade=15),
                           self.caption(line["text"], 654, 512, 31, gap=46, fade=15)]
            elif line.get("card") == "the_end":
                layers.append(self.caption(line["text"], 650, 270, 72, fade=15))
            else:
                layers.append(self.image("talk_floor", at=start))
                if right == "katsu_blast":
                    for i, (dx, dy) in enumerate([(-155, -138), (161, -174), (-196, -61), (192, -69), (44, -191)], 1):
                        layers.append(self.image(f"katsu_blast_{i}", at=start, to=start + 40, exitX=dx, exitY=dy, clip=True))
                elif right != "none":
                    picture = "amitie_" + right if right in RIGHT else right
                    layers.append(self.image(picture, at=start, dx=-59 if epilogue else 0,
                                             enterY=68 if right != right_old or line.get("amitie_again") else 0,
                                             move=23, bob=10 if "phoenix" in right or right == "scylla" else 0,
                                             alpha=line.get("fade", 1), clip=True))
                if left != "none":
                    animate = left != left_old or left == "hop" or line.get("don_again")
                    layers.append(self.image(LEFT[left], at=start, dx=-890 if left == "katsu" else 0,
                                             mirror=left == "katsu", enterY=84 if animate and left in ("hop", "cheer") else 0,
                                             shake=17 if animate and left in ("angry", "shock") else 0, move=27))
                if line.get("fx") == "harpies":
                    layers.append(self.image("harpies", at=start, bob=8))
                bubble = line.get("bubble", "don")
                if bubble != "none":
                    pic, bx, by, *offset = BUBBLES[bubble]
                    dx, dy = offset or (0, 0)
                    epilogue_dx = -85 if epilogue else 0
                    layers += [self.image("bubble_" + pic, dx=dx + epilogue_dx, dy=dy, at=start, mirror=bool(offset)),
                               self.caption(line["text"], bx + epilogue_dx, by, 30, gap=40, width=660, ink=True, at=start)]
            last = index == len(scene["lines"]) - 1
            layers.append(self.image("hint_face" if last else "hint_rim", at=start + (9 if last else 45), fade=15))
            se = line.get("se", [])
            if isinstance(se, str):
                se = [se]
            pages.append(dict(layers=layers, hold=start + 30, auto=start + 1200, soundAt=start,
                              sounds=[self.sound("se_" + name) for name in se],
                              music=self.sound(MUSIC[line["bgm"]]) if line.get("bgm") in MUSIC else ""))
        return dict(layers=shared, pages=pages)

    def intro(self, scene):
        pages = []
        if "story" in scene:
            story = scene["story"]
            holds = story["holds"]

            def time(frame):
                return frame + sum(seconds * 60 for at, seconds in holds if at <= frame)

            layers = [self.image("prologue_frame")]
            layers.extend(self.caption(line["text"], 640, line["y"], line.get("size", 33),
                                       at=time(line["at"]), fade=30, width=1160) for line in story["lines"])
            layers.extend(self.image(pic["key"], at=time(pic["at"]), fade=28) for pic in story["pics"])
            layers.append(self.image("prologue_world", at=time(329), fade=95))
            pages.append(dict(layers=layers, hold=time(278), auto=time(430)))
        for index, page in enumerate(scene["pages"]):
            layers = [self.image("prologue_world"), self.image(page["panel"])]
            if "title" in page:
                layers.append(self.caption(page["title"], 640, page.get("title_y", 365), 58, gap=78, width=990))
            if "tab" in page:
                a, b, y = page.get("tab_span", [136, 496, 89])
                layers.append(self.caption(page["tab"], (a + b) / 2, y, 24, width=b-a-12))
            if "header" in page:
                layers.append(self.caption(page["header"], 640, 167, 42, width=1030, ink=True))
            for i, item in enumerate(page.get("items", [])):
                timing = {key: item[key] for key in ("at", "to", "fade", "wave", "dim") if key in item}
                if "key" in item:
                    layers.append(self.image(item["key"], dx=item.get("dx", 0), scale=item.get("scale", 1),
                                             enterX=item.get("slide", 0), move=item.get("fade", 0), **timing))
                if "text" in item:
                    # The lucky caption belongs at the burst's radial centre, not over the chest lid.
                    x = 887 if item.get("key") == "event_lucky" else item["x"]
                    size = item.get("size", 24 if item.get("key") == "event_lucky" else 28)
                    layers.append(self.caption(item["text"], x, item["y"], size,
                                               gap=item.get("gap", 30), width=item.get("width", 640),
                                               ink=item.get("style") != "light", **timing))
                if item.get("pop"):
                    at = item.get("at", 0)
                    layers += [self.image("stones_pop_chest", at=at, to=at+40, enterY=25, move=40),
                               self.image("stones_pop_glow", at=at+41, fade=10),
                               self.image("stones_pop_open", at=at+41),
                               self.image("stones_pop_plus", at=at+46, fade=32)]
            for i in range(len(scene["pages"])):
                layers.append(dict(x=640+(i-(len(scene["pages"])-1)/2)*24, y=638, dot=True, active=i==index))
            pages.append(dict(layers=layers, hold=24, loop=page.get("loop")))
        return dict(pages=pages)

    def reveal(self, name, scene, title):
        stage = scene.get("stage", 1)
        kind = scene["kind"]
        if kind == "stage":
            layers = [self.image(scene["from"]), self.image(scene["to"], at=45, fade=30)]
            base_key = f"stage{stage}"
            for key in (scene.get("haze"), base_key + "_shadows", base_key + "_enemies", scene.get("glow")):
                if key in self.textures:
                    layers.append(self.image(key, at=85, fade=35))
            layers += [self.image("stage_lines_green", at=125, fade=18),
                       self.caption(title, 640, scene.get("title_y", 296), 70, at=125, fade=18)]
        elif kind == "boss":
            layers = [self.image(scene.get("from", "stage_maou"))]
            if "to" in scene:
                layers.append(self.image(scene["to"], at=55, fade=30))
            if "throne" in scene:
                layers.append(self.image(scene["throne"]))
            if "scenery" in scene:
                key, x, y = scene["scenery"]
                layers.append(self.image(key, x=x, y=y, at=55, fade=30))
            if stage in BOSSES:
                key, x, y = BOSSES[stage]
                dx, dy = scene["rest"]
                layers.append(self.image("boss_" + key, x=x+dx, y=y+dy, bottom=stage==2, at=115, fade=12,
                                         enterY=200, move=16, drop=True))
            else:
                for key, x, y in [("legs", 852, 596), ("head", 833, 425), ("thumb", 733, 541), ("finger", 967, 498)]:
                    layers.append(self.image("boss_maou_" + key, x=x, y=y, at=110, fade=30))
            if scene.get("vignette"):
                layers.append(self.image("boss_vignette", at=115, fade=20))
            if scene.get("aura"):
                data = scene["aura"]
                key, x, y = data["items"] if isinstance(data, dict) else data
                layers.append(self.image(key, x=x, y=y, at=220, fade=65, scale=data.get("s", 1) if isinstance(data, dict) else 1, pulse=0.12))
            layers += [self.image("boss_title_band", at=200, fade=25),
                       self.caption(scene["name"], 640, 215, 68, at=220, fade=18)]
            if scene.get("emblem"):
                layers.append(self.image(scene["emblem"], x=640, y=373, at=235, fade=23))
        else:
            layers = [self.image(scene.get("backdrop", "prologue_world")),
                      self.image("bond_max_panel" if name == "bond_max" else "reward_panel", at=20, fade=25),
                      self.caption(scene.get("name", scene.get("message", title)), 640, 378, 55,
                                   gap=62, width=1000, at=45, fade=22)]
        return dict(pages=[dict(layers=layers, hold=255 if kind in ("stage", "boss") else 70)])

    def run(self, root):
        source = self.skin / "Scripts/song_select/battle_story"
        ids = ["prologue", "battle_power", "stones", "event", "boss_rules", "epilogue", "bond_max"]
        ids += [p.stem for p in sorted(source.glob("*.lua")) if re.match(r"(chat|stage|boss|reward)_\d", p.stem)]
        self.scenes = {key: read_table(source / (key + ".lua")) for key in ids}
        stages = {3: ("岩山", "Rocky Mountains"), 5: ("海辺", "Seaside"), 7: ("火山", "Volcano"), 9: ("さいはて", "World's End")}
        fallback = {"epilogue": ("エピローグ", "Epilogue"), "prologue": ("プロローグ", "Prologue"),
                    "bond_max": ("絆レベル最大", "Maximum Bond")}
        for name, scene in self.scenes.items():
            self.pictures, self.sounds = {}, {}
            kind = scene["kind"]
            stage = scene.get("stage", 1)
            title = scene.get("title") or scene.get("name") or (scene.get("pages") or [{}])[0].get("title")
            if not title and kind == "chat":
                title = self.scenes.get(f"chat_{stage}_{scene.get('node', 1)}", {}).get("title")
            if not title:
                ja, en = fallback.get(name, stages.get(stage, (name, name)) if kind == "stage" else (name, name))
                title = {"ja": ja, "en": en}
            script = dict(id=name, kind=kind, title=title, visual="pytaiko-green", stage=stage,
                          node=scene.get("node", 0), half=scene.get("half", ""),
                          nextBond=scene.get("next_bond", 0), epilogue=scene.get("epilogue", False),
                          music=self.sound(MUSIC[scene.get("bgm", "main" if kind == "chat" else "prologue")]))
            if kind == "chat":
                script.update(self.chat(scene))
            elif kind == "intro":
                script.update(self.intro(scene))
            else:
                script.update(self.reveal(name, scene, title))
            out = root / name
            out.mkdir(parents=True, exist_ok=True)
            for key, path in self.pictures.items():
                shutil.copyfile(path, out / (key + ".png"))
            for key, path in self.sounds.items():
                copy_sound(path, out / (key + ".bytes"))
            (out / "story.json").write_text(json.dumps(script, ensure_ascii=False, indent=2) + "\n")

    def battle_assets(self, root):
        for folder, group, prefixes in [
            ("stage", self.stage, ("stage_",)),
            # Everything the battle overlay draws: enemies, bosses and what they throw, the special moves.
            ("hud", self.battle, ("",)),
            ("result", self.result, ("",)),
            ("select", self.skin / "Graphics/song_select/enso_battle",
             ("sky", "card", "partner_", "stage_", "exp_", "boss_life_", "stone_token", "footer", "skill_", "token_slash", "token_digits")),
            ("lane", self.skin / "Graphics/game/lane", ("battle_1p_lane_cover", "battle_2p_lane_cover")),
        ]:
            out = root / folder
            out.mkdir(parents=True, exist_ok=True)
            metadata = json.loads((group / "texture.json").read_text())
            selected = {name: info for name, info in metadata.items() if name.startswith(prefixes)}
            for name in selected:
                shutil.copyfile(group / (name + ".png"), out / (name + ".png"))
            (out / "layout.json").write_text(json.dumps(selected, indent=2) + "\n")
        self.arc_assets(root)
        self.select_assets(root)
        self.support_assets(root)
        labels = json.loads((self.skin / "text_config.json").read_text())
        labels = {key: entry["text"] for key, entry in labels.items()
                  if key.startswith("battle_stage_") or key == "battle_partner_amitie"}
        (root / "select/labels.json").write_text(json.dumps(labels, ensure_ascii=False, indent=2) + "\n")
        # The result board's words: what a reward is, and where a new special move is set.
        texts = json.loads((self.skin / "text_config.json").read_text())
        (root / "result/labels.json").write_text(json.dumps(
            {key: texts[key]["text"] for key in ("battle_reward_move", "battle_tip_move")}, ensure_ascii=False, indent=2) + "\n")
        # The bosses' interceptions are code in the skin; they are played into data (needs lua on the PATH).
        baked = root / "intercept"
        baked.mkdir(parents=True, exist_ok=True)
        subprocess.run(["lua", str(Path(__file__).resolve().parent / "bake-enso-intercepts.lua"),
                        str(self.skin / "Scripts/game/enso_intercepts.lua"), str(baked)], check=True)
        # The fight's sounds and the result board's are two sets: some names are in both.
        for sources, folder in [
            (sorted((self.skin / "Sounds/game/enso_battle").glob("*.ogg")), "sound"),
            # The count-up tick is the ordinary result screen's.
            (sorted((self.skin / "Sounds/battle_result").glob("*.ogg")) + [self.skin / "Sounds/result/num_up.ogg"], "result_sound"),
        ]:
            out = root / folder
            out.mkdir(parents=True, exist_ok=True)
            for source in sources:
                # NAME_start.ogg beside NAME.ogg is that sound's lead-in, joined into it by copy_sound.
                whole = source.with_name(source.stem.removesuffix("_start") + ".ogg")
                if not (source.stem.endswith("_start") and whole.is_file()):
                    copy_sound(source, out / (source.stem + ".bytes"))


    def support_assets(self, root):
        for target, group in [("support", "song_select/ai_battle"), ("guide", "global/indicator")]:
            source = self.skin / "Graphics" / group
            out = root / target
            out.mkdir(parents=True, exist_ok=True)
            layout = json.loads((source / "texture.json").read_text())
            for key, value in layout.items():
                image = source / (key + ".png")
                if image.exists():
                    shutil.copyfile(image, out / image.name)
                if isinstance(value, list):
                    layout[key] = value[0]
            (out / "layout.json").write_text(json.dumps(layout, indent=2) + "\n")
        labels = json.loads((self.skin / "text_config.json").read_text())["indicator_text"]["text"]
        (root / "guide/labels.json").write_text(json.dumps(labels, ensure_ascii=False) + "\n")

    def arc_assets(self, root):
        source = self.skin / "Graphics/game"
        out = root / "arc"
        out.mkdir(parents=True, exist_ok=True)
        layout = {}
        for group, name in [("balloon", "rainbow_angled"), ("hit_effect", "firework"), ("notes", "notes_atlas")]:
            folder = source / group
            metadata = json.loads((folder / "texture.json").read_text())
            layout[name] = metadata.get(name, {})
            if group == "notes":
                layout[name] = {"crop": [metadata[str(note)]["crop"][0] for note in range(1, 5)]}
            shutil.copyfile(folder / (name + ".png"), out / (name + ".png"))
        (out / "layout.json").write_text(json.dumps(layout, indent=2) + "\n")

    def select_assets(self, root):
        source = self.skin / "Graphics/song_select"
        out = root / "wheel"
        out.mkdir(parents=True, exist_ok=True)
        texts = json.loads((self.skin / "text_config.json").read_text())
        labels = {key: value["text"] for key, value in texts.items() if key.startswith("diff_tower_")}
        (out / "labels.json").write_text(json.dumps(labels, ensure_ascii=False, indent=2) + "\n")
        layout = {}
        for group, keys in {
            "global": ("song_select_", "difficulty_select_", "arrow", "song_num_bg"),
            "box": ("folder_texture", "folder_clip", "folder_graphic", "folder_top", "back_icon"),
            "yellow_box": ("yellow_box_", "difficulty_bar", "star", "s_crown", "crown_", "song_count_back", "shadow_", "branch_indicator"),
            "diff_select": ("diff_tower", "back_", "option_", "1p_", "2p_", "ura_oni_plate"),
        }.items():
            folder = source / group
            for name, info in json.loads((folder / "texture.json").read_text()).items():
                if not name.startswith(keys) or name.endswith("_half"):
                    continue
                if (folder / (name + ".png")).is_file():
                    shutil.copyfile(folder / (name + ".png"), out / (name + ".png"))
                    layout[name] = info if isinstance(info, dict) else info[0]
                else:
                    for frame in (folder / name).glob("*.png"):
                        key = f"{name}_{frame.stem}"
                        shutil.copyfile(frame, out / (key + ".png"))
                        layout[key] = {k: v for k, v in info.items() if k in ("x", "y")}
        # The default Don stands behind the battle partner in the selection screen.
        shutil.copyfile(self.story / "don_normal.png", root / "select/don_normal.png")
        select_layout = root / "select/layout.json"
        select_data = json.loads(select_layout.read_text())
        select_data["don_normal"] = {}
        select_layout.write_text(json.dumps(select_data, indent=2) + "\n")
        (out / "layout.json").write_text(json.dumps(layout, indent=2) + "\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("skin", type=Path)
    args = parser.parse_args()
    importer = Importer(args.skin)
    importer.run(Path("Assets/OurTaiko/Stories"))
    importer.battle_assets(Path("Assets/OurTaiko/Resources/EnsoBattle"))


if __name__ == "__main__":
    main()
