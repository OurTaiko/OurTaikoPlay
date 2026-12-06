"""Import the local PyTaikoGreen skin as C# player assets and story data.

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
import tempfile

LOOP_POINTS = Path(__file__).resolve().parent.parent / "Tools/audio-loop/loop_points.py"
# The content's manifest (content.json, BattleSeriesContent): the series it is and the version of the
# content. The series' code (EnsoBattleSeries.ContentVersion) names the version it was written for and
# leaves the series out of the game on any other: raise both together.
SERIES = "enso_battle"
CONTENT_VERSION = 1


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


MUSIC = {"main": "bgm", "boss": "bgm_boss", **{f"info{i}": f"bgm_info{i}" for i in range(2, 6)},
         "prologue": "bgm_prologue"}

# What the skin's players (chat.lua, boss.lua, intro.lua, reward.lua) keep of this campaign, written into
# the scripts so that the game's players, which every series uses, name none of it.

# chat.lua's casts. The right-hand one (Amitie's place, and the guests'): a pose rises from behind the
# floor by `hop` px when it comes on, or floats by `float`; katsu_blast's pieces fly apart (dx, dy a frame).
RIGHT = {
    "bust": {"key": "amitie_bust"}, "bust_worried": {"key": "amitie_bust_worried"}, "mic": {"key": "amitie_mic"},
    "smile": {"key": "amitie_smile", "hop": 84}, "worried": {"key": "amitie_worried", "hop": 84},
    "joy": {"key": "amitie_joy", "hop": 114}, "think": {"key": "amitie_think", "hop": 78},
    "spin": {"key": "amitie_spin", "hop": 113}, "sword": {"key": "amitie_sword", "hop": 35},
    "lakis": {"key": "lakis", "hop": 36}, "katsu": {"key": "katsu", "hop": 11},
    "katsu_caught": {"key": "katsu_caught", "hop": 10},
    "katsu_blast": {"blast": [["katsu_blast_1", -6, -9], ["katsu_blast_2", 7, -11], ["katsu_blast_3", -9, -3],
                              ["katsu_blast_4", 10, -5], ["katsu_blast_5", 2, -13]]},
    "scylla": {"key": "scylla", "float": 18}, "dragon_shadow": {"key": "dragon_shadow", "float": 6},
    "phoenix": {"key": "phoenix", "float": 10}, "phoenix_shadow": {"key": "phoenix_shadow", "float": 10},
}
# The left-hand one (Don's place), with the motion each pose plays as it comes on.
LEFT = {
    "normal": {"key": "don_normal"}, "hop": {"key": "don_normal", "motion": "hop"},
    "angry": {"key": "don_angry", "motion": "shake"}, "cheer": {"key": "don_cheer", "motion": "jump"},
    "shock": {"key": "don_shock", "motion": "shake"}, "katsu": {"key": "katsu", "dx": -890, "mirror": True},
}
# The words' centre per bubble; the `_r` ones are mirrored (the tail on the right-hand side) and moved.
BUBBLES = {
    "don": {"key": "bubble_don", "x": 640, "y": 272},
    "don_r": {"key": "bubble_don", "mirror": True, "dx": 1, "x": 640, "y": 272},
    "amitie": {"key": "bubble_amitie", "x": 639, "y": 272},
    "shout": {"key": "bubble_shout", "x": 642, "y": 252},
    "shout_r": {"key": "bubble_shout", "mirror": True, "dx": 49, "dy": 16, "x": 650, "y": 270},
    "shout_amitie": {"key": "bubble_shout_amitie", "x": 639, "y": 270},
    "cloud": {"key": "bubble_cloud", "x": 591, "y": 265},
    "cloud_r": {"key": "bubble_cloud", "mirror": True, "dx": 48, "dy": 9, "x": 660, "y": 272},
    "cloud_big": {"key": "bubble_cloud_big", "x": 621, "y": 251},
    "cloud_big_r": {"key": "bubble_cloud_big", "mirror": True, "dx": 17, "dy": 21, "x": 640, "y": 272},
    "think": {"key": "bubble_think", "x": 628, "y": 272},
    "spike": {"key": "bubble_spike", "x": 631, "y": 272},
    "spike_yellow": {"key": "bubble_spike_yellow", "x": 631, "y": 272},
    "cloud_yellow": {"key": "bubble_cloud_yellow", "x": 635, "y": 272},
    "wide": {"key": "bubble_wide", "x": 639, "y": 272},
    "wide_r": {"key": "bubble_wide", "mirror": True, "dx": 32, "x": 639, "y": 272},
    "burst": {"key": "bubble_burst", "x": 615, "y": 272},
    "burst_r": {"key": "bubble_burst", "mirror": True, "x": 615, "y": 272},
    "burst_big": {"key": "bubble_burst_big", "x": 609, "y": 264},
    "burst_big_r": {"key": "bubble_burst_big", "mirror": True, "x": 609, "y": 264},
    "arrow": {"key": "bubble_arrow", "x": 658, "y": 272},
    "arrow_r": {"key": "bubble_arrow", "mirror": True, "dx": -28, "x": 639, "y": 272},
    "box": {"key": "bubble_box", "x": 639, "y": 272},
    "box_r": {"key": "bubble_box", "mirror": True, "x": 639, "y": 272},
}
# A talk starts with Amitie's bust and Don standing unless its first line says otherwise, in Don's bubble
# where a line names none (or one there is not).
FIRST_RIGHT, FIRST_LEFT, PLAIN_BUBBLE = "bust", "normal", "don"
# The route along the bottom of a field stage's talk: its pictures (the last stage's are its own, without
# the islands' tops or the barrier's words) and its nodes 0..5 along the path (0: off the left edge): the
# marker's x, the streak's x and width, and the ring's, the title's and the cursor's x (first and step).
ROUTE_FINAL_STAGE = 9
ROUTE_NODES = {
    "markerX": [-165, 191.5, 373.5, 550.5, 732.5, 904.4],
    "streakX": [-418.5, -228.5, 6.5, 174.5, 238.5, 284.5], "streakScale": [1, 1, 1, 1, 1.246, 1.627],
    "ringX": [198.4, 380.4, 561.4, 738.4, 919.4], "titleX": [199.4, 380.1, 560.8, 741.5, 922.4],
    "cursor": [205.7, 180.4],
}
ROUTE_SOUNDS = [[60, "se_route1"], [84, "se_route2"], [100, "se_route3"]]
# Where the sparkles twinkle on the ending's picture.
ENDING_SPARKLES = [[807, 257], [308, 430], [930, 436], [413, 263], [145, 115]]
# The stars that twinkle on the world's picture (prologue_world) and on the ending's: a centre, and per
# star its scale, its offset from the centre and whether it twinkles in the second phase, out of step
# with the rest.
WORLD_TWINKLES = {"x": 642.4, "y": 360.2, "spots": [
    [1, 217.65, 67.95, 0], [.727, -185, 188.4, 0], [.455, -176.6, 37.9, 0], [.424, -17.9, 32.75, 0],
    [.606, -221.15, -74.25, 0], [.424, -185.9, -277.25, 0], [.424, 421.1, -295.25, 0], [.333, 444.2, -277.75, 1],
    [.303, 546.85, -309.95, 0], [.342, 609.25, -197.7, 1], [.303, 104.9, -270.95, 0], [.152, -210.55, -321.8, 0],
    [.364, -300.5, -301.6, 1], [.364, -372.45, -298.6, 0], [.303, -424.05, -268.95, 1], [.242, -592.6, -242.3, 0],
    [.727, -603.95, -208.55, 1], [.273, -569.3, 66.85, 0], [.183, -337.2, 137.35, 1], [1, -201.35, 61.95, 1],
    [.636, 190.15, 190.9, 1], [.364, 187.5, 32.4, 1], [.364, -137.5, 228.35, 1], [.364, -195.5, -103.6, 1],
    [.424, -109.9, -290.25, 1],
]}
ENDING_TWINKLES = {"x": 642, "y": 360, "spots": [
    [.727, -185, 188.4, 0], [.455, -176.6, 37.9, 0], [.424, -17.9, 32.75, 0], [.606, -221.15, -74.25, 0],
    [.424, -185.9, -277.25, 0], [.424, 421.1, -295.25, 0], [.333, 444.2, -277.75, 1], [.303, 546.85, -309.95, 0],
    [.342, 609.25, -197.7, 1], [.303, 104.9, -270.95, 0], [.152, -210.55, -321.8, 0], [.364, -300.5, -301.6, 1],
    [.364, -372.45, -298.6, 0], [.303, -424.05, -268.95, 1], [.242, -592.6, -242.3, 0], [.727, -603.95, -208.55, 1],
    [.273, -569.3, 66.85, 0], [.183, -337.2, 137.35, 1], [.364, -137.5, 228.35, 1], [.364, -195.5, -103.6, 1],
    [.424, -109.9, -290.25, 1],
]}
# The stones page's chest that jumps, opens and gives a stone.
POP = {"chest": "stones_pop_chest", "glow": "stones_pop_glow", "open": "stones_pop_open", "plus": "stones_pop_plus"}
# boss.lua: the last boss's reveal (its shadow before it, the flames rising before it, the words over
# its name) and the throne room that shakes as Maou stamps behind it (from, to, frames a shake).
DRAGON_SHADOW = {"key": "boss_dragon_shadow", "x": 854, "y": 360, "at": 139, "to": 159}
DRAGON_FLAMES = {"key": "boss_dragon_flames", "at": 109, "x": [330, 990]}
FINAL_TITLE = {"ja": "最終決戦", "en": "Final Battle"}
THRONE_QUAKE = [140, 202, 12]


class Importer:
    def __init__(self, skin):
        self.skin = skin
        self.story = skin / "Graphics/song_select/battle_story"
        self.stage = skin / "Graphics/game/battle_stage"
        self.battle = skin / "Graphics/game/enso_battle"
        self.audio = skin / "Sounds/song_select/battle_story"
        self.result = skin / "Graphics/battle_result/board"
        self.textures = {}
        self.placed = {}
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

    def export(self, name, scene):
        """A story is played in the game by the game's player of its kind (Runtime/Story: StoryChat,
        StoryIntro, StoryStageReveal, StoryBossReveal, StoryReward), which every series uses. It reads
        the skin's scene table, with a talk's cast named by side (right, left) rather than by who stands
        there. Here the table is written out with what the player needs beside it: where the pictures sit
        in the skin's layout, the skin's words, the sounds a reveal plays on its frames (cues), and what
        the skin's players keep of this campaign (a talk's cast and route, the stars on its pictures, the
        last boss's and Maou's own touches), so that the game's players name none of it. One page lists
        the story's pictures and sounds, which the game loads before the story plays; nothing is drawn
        from that page."""
        kind, stage = scene["kind"], scene.get("stage", 1)
        scene = dict(scene)
        keys, sounds, words, music = ["hint_face"], [], ["battle_story_end"], [scene.get("bgm", "main")]
        extra, cues = {}, []
        if kind == "stage":
            base = scene["key"]
            keys += [scene.get("haze"), base + "_shadows", base + "_enemies", scene.get("glow"), "stage_lines_white", "stage_lines_green"]
            sounds += [scene.get("ambience"), "vo_stage_amt", "se_stage_enemies"]
            words.append(f"battle_stage_{stage}")
            if scene.get("ambience"):
                cues.append([200, scene["ambience"]])
            cues += [[222, "vo_stage_amt"], [237, "se_stage_enemies"]]
        elif kind == "boss":
            aura = scene.get("aura")
            if aura:
                # { key, x, y, s = ..., at = ..., peak = ... } reads as its list and its fields.
                key, x, y = aura["items"]
                scene["aura"] = dict(key=key, x=x, y=y, **{k: v for k, v in aura.items() if k != "items"})
            plate = scene.get("plate")
            keys += [scene.get("throne"), "boss_vignette", (scene.get("aura") or {}).get("key"), "boss_lines",
                     "boss_title_band", "boss_title_line", scene.get("emblem"), plate, plate and plate + "_glow"]
            # The sounds on the reveal's frames: the boss's entrance, then its title at 187.
            if scene["entry"] == "dragon":
                keys += ["boss_dragon_shadow", "boss_dragon_flames"]
                sounds += ["se_dragon_appear", "se_boss_title", "vo_lastboss_amt", "se_boss_subtitle"]
                cues += [[140, "se_dragon_appear"], [187, "se_boss_title"], [187, "vo_lastboss_amt"], [227, "se_boss_subtitle"]]
                extra.update(shadow=DRAGON_SHADOW, flames=DRAGON_FLAMES, finalTitle=FINAL_TITLE)
            elif scene["entry"] == "maou":
                sounds += ["se_maou_quake", "se_maou_appear"]
                cues += [[THRONE_QUAKE[0], "se_maou_quake"], [189, "se_maou_appear"]]
                extra["quake"] = THRONE_QUAKE
            else:
                sounds += ["se_boss_fall", "se_boss_land", "se_boss_title", "vo_boss_amt", "se_boss_subtitle"]
                cues += [[scene.get("fall", 120), "se_boss_fall"], [scene.get("land", 138), "se_boss_land"],
                         [187, "se_boss_title"], [187, "vo_boss_amt"], [240, "se_boss_subtitle"]]
            music = ["boss"]
            words.append(f"battle_stage_{stage}")
        elif kind == "intro":
            keys += ["prologue_world", "twinkle", "hint_rim", "page_arrow"]
            sounds.append("vo_explain")
            cues.append([6, "vo_explain"])
            words.append("battle_story_page")
            story = scene.get("story")
            if story:
                keys += ["prologue_frame"] + [pic["key"] for pic in story["pics"]]
            else:
                extra["twinkles"] = WORLD_TWINKLES
            pages = []
            for page in scene.get("pages", []):
                keys.append(page["panel"])
                if "sparkles" in page:
                    keys += ["rules_sparkle_purple", "rules_sparkle_teal", "rules_sparkle_blue"]
                if "sound" in page:
                    sounds.append(page["sound"][1])
                items = []
                for item in page.get("items", []):
                    keys.append(item.get("key"))
                    if "icon" in item:
                        keys.append(item["icon"][0])
                    if item.get("pop"):
                        keys += list(POP.values())
                        item = {**item, "pop": POP}
                    items.append(item)
                pages.append({**page, "items": items} if "items" in page else page)
            if "pages" in scene:
                scene["pages"] = pages
        elif kind == "reward":
            if "message" in scene:
                keys += ["ending_art", "bond_max_panel", "twinkle"]
                sounds.append("vo_bond_max")
                cues.append([0, "vo_bond_max"])
                extra["twinkles"] = ENDING_TWINKLES
            else:
                keys += ["reward_tint", "reward_band", "reward_beam", "reward_glow", "reward_streak", "reward_shadow",
                         "reward_panel", "reward_sparkle"]
                sounds += ["se_reward_beam", "se_reward_flash"]
                cues += [[0, "se_reward_beam"], [20, "se_reward_flash"]]
        else:
            final = stage == ROUTE_FINAL_STAGE
            keys += ["route_path_final" if final else "route_path", "route_marker_final" if final else "route_marker",
                     "route_streak", f"route_islands_{stage}", f"route_islands_top_{stage}", "route_seal_aura", "route_seal",
                     "route_pillar", "route_ring", "route_sparkle", "route_cursor", "talk_band", "talk_floor", "hint_rim"]
            sounds += ["se_route1", "se_route2", "se_route3"]
            if "next_bond" in scene:
                sounds.append("se_nextlevel")
            words += ["battle_story_barrier", "battle_story_next", "battle_story_next_bond", "battle_story_epilogue",
                      "battle_story_final", "battle_story_stage", "battle_story_first_half", "battle_story_second_half",
                      f"battle_stage_{stage}"]
            for line in scene["lines"]:
                amitie, don, bubble = line.get("amitie"), line.get("don"), line.get("bubble")
                if amitie == "katsu_blast":
                    keys += [f"katsu_blast_{i}" for i in range(1, 6)]
                elif amitie and amitie != "none":
                    keys.append(amitie if amitie in ("lakis", "katsu", "katsu_caught", "scylla", "dragon_shadow", "phoenix",
                                                     "phoenix_shadow") else "amitie_" + amitie)
                if don and don != "none":
                    keys.append({"hop": "don_normal", "katsu": "katsu"}.get(don, "don_" + don))
                if bubble and bubble != "none":
                    keys.append("bubble_" + bubble.removesuffix("_r"))
                if line.get("fx"):
                    keys.append(line["fx"])
                if line.get("card") == "ending":
                    keys += ["ending_art", "ending_panel", "ending_sparkle"]
                se = line.get("se")
                sounds += ["se_" + name for name in (se if isinstance(se, list) else [se] if se else [])]
                if line.get("bgm") in MUSIC:
                    music.append(line["bgm"])
            # The talk starts with Amitie's bust and Don standing unless its first line says otherwise.
            keys += ["amitie_bust", "don_normal", "bubble_don"]
            if not scene.get("epilogue"):
                # chat.lua asks for chat_<stage>_<n>; a stage whose talks have halves (5_1a) has none by that name.
                extra["nodeTitles"] = [self.scenes.get(f"chat_{stage}_{n}", {}).get("title") or {"ja": f"{stage}-{n}"}
                                       for n in range(1, 6)]
                extra["route"] = {"path": "route_path_final" if final else "route_path",
                                  "marker": "route_marker_final" if final else "route_marker",
                                  "islands": f"route_islands_{stage}",
                                  **({} if final else {"islandsTop": f"route_islands_top_{stage}", "barrier": True}),
                                  **ROUTE_NODES}
                cues += ROUTE_SOUNDS
                # Stages 1 and 3 have their name on a banner; the others a pill naming the talk.
                if stage < 5 and scene.get("half") != "final":
                    extra["banner"] = True
            # The cast by side, each line's bubble said: a line names a pose of the right-hand cast (Amitie's
            # place in the skin), of the left-hand one (Don's) and its bubble, from the tables beside it.
            lines, right, left, bubbles = [], {}, {}, {}
            for n, line in enumerate(scene["lines"]):
                line = {{"amitie": "right", "don": "left", "amitie_again": "right_again", "don_again": "left_again"}.get(k, k): v
                        for k, v in line.items()}
                if n == 0:
                    line.setdefault("right", FIRST_RIGHT)
                    line.setdefault("left", FIRST_LEFT)
                if "card" not in line and line.get("bubble") != "none" and line.get("bubble") not in BUBBLES:
                    line["bubble"] = PLAIN_BUBBLE
                for table, side, used in ((RIGHT, "right", right), (LEFT, "left", left), (BUBBLES, "bubble", bubbles)):
                    if line.get(side) in table:
                        used[line[side]] = table[line[side]]
                if line.get("card") == "ending":
                    extra["endingSparkles"] = ENDING_SPARKLES
                lines.append(line)
            scene["lines"] = lines
            extra["cast"] = {"right": right, "left": left, "bubbles": bubbles}
        keys = list(dict.fromkeys(key for key in keys if key in self.textures and self.textures[key][0].parent == self.story))
        layers = [self.image(key) for key in keys]
        texts = json.loads((self.skin / "text_config.json").read_text())
        tracks = [self.sound(MUSIC[key]) for key in dict.fromkeys(music)]
        if cues:
            extra["cues"] = cues
        return dict(scene=scene, music=tracks[0], **extra,
                    layout={key: [layer["x"], layer["y"]] for key, layer in zip(keys, layers)},
                    words={key: texts[key]["text"] for key in dict.fromkeys(words) if key in texts},
                    pages=[dict(layers=layers, sounds=[s for s in map(self.sound, dict.fromkeys(filter(None, sounds))) if s] + tracks[1:])])

    def place(self, target, write):
        """Writes a picture or sound that stories share: each name once (write(path) makes it). Two
        stories that would give one name different content stop the import."""
        if target not in self.placed:
            write(target)
            self.placed[target] = target.read_bytes()
            return
        with tempfile.TemporaryDirectory() as scratch:
            other = Path(scratch) / target.name
            write(other)
            if other.read_bytes() != self.placed[target]:
                raise SystemExit(f"{target}: two stories give this name different content")

    def run(self, root, only=None):
        """Writes the stories into root (the series' story folder): scripts/<id>.json, and the pictures
        and sounds they name, each once for all of them, in art/<name>.png and sound/<name>.bytes.
        only: the story ids to write (all of them without it)."""
        source = self.skin / "Scripts/song_select/battle_story"
        ids = ["prologue", "battle_power", "stones", "event", "boss_rules", "epilogue", "bond_max"]
        ids += [p.stem for p in sorted(source.glob("*.lua")) if re.match(r"(chat|stage|boss|reward)_\d", p.stem)]
        self.scenes = {key: read_table(source / (key + ".lua")) for key in ids}
        stages = {3: ("岩山", "Rocky Mountains"), 5: ("海辺", "Seaside"), 7: ("火山", "Volcano"), 9: ("さいはて", "World's End")}
        fallback = {"epilogue": ("エピローグ", "Epilogue"), "prologue": ("プロローグ", "Prologue"),
                    "bond_max": ("絆レベル最大", "Maximum Bond")}
        for name, scene in self.scenes.items():
            if only and name not in only:
                continue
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
                          nextBond=scene.get("next_bond", 0), epilogue=scene.get("epilogue", False))
            script.update(self.export(name, scene))
            for folder in ("scripts", "art", "sound"):
                (root / folder).mkdir(parents=True, exist_ok=True)
            for key, path in self.pictures.items():
                self.place(root / "art" / (key + ".png"), lambda target, path=path: shutil.copyfile(path, target))
            for key, path in self.sounds.items():
                self.place(root / "sound" / (key + ".bytes"), lambda target, path=path: copy_sound(path, target))
            (root / "scripts" / (name + ".json")).write_text(json.dumps(script, ensure_ascii=False, indent=2) + "\n")

    # The result board's damage box has a window beside the boss's life where the original game
    # shows the boss; the skin has no picture for it and leaves it black. These are this game's
    # own: each boss's battle picture, cut to the window (121x70 on the 720p board, kept at twice
    # that) over a dark ground of its stage's colour. Per stage: the picture, how wide its trimmed
    # drawing is scaled to, where its middle sits from the window's, and the ground's two colours.
    BOSS_PORTRAITS = {
        2: ("boss_ghost_wood", 250, 0, -45, "#1d3a16", "#07120a"),
        4: ("boss_basilisk", 300, 50, -125, "#3a2f12", "#120d05"),
        6: ("boss_scylla", 230, 0, -10, "#15264a", "#060a16"),
        8: ("boss_phoenix", 300, 60, -35, "#4a1f0c", "#160804"),
        10: ("boss_dragon_king", 330, -10, -50, "#2a0f33", "#0a040e"),
        11: ("boss_maou_head", 180, 0, 4, "#3a1238", "#100510"),
    }

    def boss_portraits(self, root, out):
        width, height = 242, 140
        made = {}
        for stage, (key, scaled, dx, dy, top, bottom) in self.BOSS_PORTRAITS.items():
            name = "boss_portrait_%d" % stage
            subprocess.run(["magick", "-size", "%dx%d" % (width, height), "gradient:%s-%s" % (top, bottom),
                "(", str(self.battle / (key + ".png")), "-trim", "+repage", "-resize", "%dx" % scaled, "-background", "none", ")",
                "-gravity", "center", "-geometry", "%+d%+d" % (dx, dy), "-composite",
                "(", "-size", "%dx%d" % (width, height), "xc:none", "-fill", "white",
                "-draw", "roundrectangle 0,0 %d,%d 6,6" % (width - 1, height - 1), ")",
                "-alpha", "set", "-compose", "DstIn", "-composite", "-depth", "8", "-strip", str(out / (name + ".png"))], check=True)
            made[name] = {}
        return made

    def battle_assets(self, root):
        for folder, group, prefixes in [
            ("stage", self.stage, ("stage_",)),
            # Everything the battle overlay draws: enemies, bosses and what they throw, the special moves.
            ("hud", self.battle, ("",)),
            ("result", self.result, ("",)),
            ("select", self.skin / "Graphics/song_select/enso_battle",
             ("sky", "card", "partner_", "stage_", "exp_", "boss_life_", "stone_", "orb_", "footer", "skill_", "token_slash", "token_digits")),
            ("lane", self.skin / "Graphics/game/lane", ("battle_1p_lane_cover", "battle_2p_lane_cover")),
        ]:
            out = root / folder
            out.mkdir(parents=True, exist_ok=True)
            metadata = json.loads((group / "texture.json").read_text())
            selected = {name: info for name, info in metadata.items() if name.startswith(prefixes)}
            for name in selected:
                shutil.copyfile(group / (name + ".png"), out / (name + ".png"))
            if folder == "result":
                selected.update(self.boss_portraits(root, out))
            (out / "layout.json").write_text(json.dumps(selected, indent=2) + "\n")
        self.arc_assets(root)
        self.select_assets(root)
        self.support_assets(root)
        labels = json.loads((self.skin / "text_config.json").read_text())
        labels = {key: entry["text"] for key, entry in labels.items()
                  if key.startswith("battle_stage_") or key == "battle_partner_amitie"}
        (root / "select/labels.json").write_text(json.dumps(labels, ensure_ascii=False, indent=2) + "\n")
        # The result board's words: what a reward is, where a new special move is set, and what the
        # event's second reward opens (the EX stage, by its name).
        texts = json.loads((self.skin / "text_config.json").read_text())
        (root / "result/labels.json").write_text(json.dumps(
            {key: texts[key]["text"] for key in ("battle_reward_move", "battle_tip_move", "battle_tip_maou", "battle_stage_11",
                                                    "ai_reward_song", "battle_reward_costume", "ai_reward_title")},
            ensure_ascii=False, indent=2) + "\n")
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
        (out / "layout.json").write_text(json.dumps(layout, indent=2) + "\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("skin", type=Path)
    args = parser.parse_args()
    importer = Importer(args.skin)
    root = Path("Packages/org.ourtaiko.series.ensobattle/Runtime/Resources/EnsoBattle")
    importer.run(root / "story")
    importer.battle_assets(root)
    (root / "content.json").write_text(json.dumps({"series": SERIES, "version": CONTENT_VERSION}) + "\n")


if __name__ == "__main__":
    main()
