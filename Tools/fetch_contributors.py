#!/usr/bin/env python3
"""Writes Assets/OurTaiko/Branding/Contributors.json, the people the Presented scene thanks
(Runtime/Scenes/PresentedScene.cs), from the contributors of the GitHub repositories in
Tools/contributors.config.json, with their avatars inlined, so the game never goes online for them.

The Build workflow runs it before every player build; the file in the repository is the last
snapshot and is what a build uses when GitHub cannot be reached (an offline or rate-limited build
keeps it and only warns). Run it locally to refresh the snapshot, then commit the file.

Config:
  repositories  "owner/name" whose contributors count, merged; ordered by commits across them
  exclude       logins to leave out, besides bots (type Bot, or a login ending in [bot])
  names         login -> name to show; otherwise the GitHub profile's name, otherwise the login

Set GITHUB_TOKEN (or GH_TOKEN) to lift the API's 60 requests an hour.
Run from the repository root:  python3 -I Tools/fetch_contributors.py [--strict]
  --strict  fail instead of keeping the snapshot when GitHub cannot be reached
"""
import base64
import json
import os
import pathlib
import sys
import urllib.error
import urllib.parse
import urllib.request

CONFIG = pathlib.Path("Tools/contributors.config.json")
OUTPUT = pathlib.Path("Assets/OurTaiko/Branding/Contributors.json")
API = "https://api.github.com"
# Shown at 180 px on the 1080p stage; GitHub serves the avatar at this size.
AVATAR_PIXELS = 256
TIMEOUT = 30


def request(url):
    headers = {"User-Agent": "OurTaikoPlay-build"}
    if url.startswith(API):
        headers["Accept"] = "application/vnd.github+json"
        token = os.environ.get("GITHUB_TOKEN") or os.environ.get("GH_TOKEN")
        if token:
            headers["Authorization"] = "Bearer " + token
    with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=TIMEOUT) as response:
        return response.read()


def api(path):
    return json.loads(request(API + path))


def is_bot(contributor, excluded):
    login = contributor.get("login") or ""
    return contributor.get("type") != "User" or login.endswith("[bot]") or login.lower() in excluded


def contributors(config):
    excluded = {login.lower() for login in config.get("exclude", [])}
    commits, avatars = {}, {}
    for repository in config["repositories"]:
        page = 1
        while True:
            batch = api(f"/repos/{repository}/contributors?per_page=100&page={page}")
            for contributor in batch:
                if is_bot(contributor, excluded):
                    continue
                login = contributor["login"]
                commits[login] = commits.get(login, 0) + contributor["contributions"]
                avatars[login] = contributor["avatar_url"]
            if len(batch) < 100:
                break
            page += 1
    names = config.get("names", {})
    people = []
    for login in sorted(commits, key=lambda login: (-commits[login], login.lower())):
        name = names.get(login) or api(f"/users/{urllib.parse.quote(login)}").get("name") or login
        avatar = avatars[login]
        avatar += ("&" if "?" in avatar else "?") + f"s={AVATAR_PIXELS}"
        people.append({"login": login, "name": name.strip(), "avatar": base64.b64encode(request(avatar)).decode("ascii")})
    return people


def main():
    strict = "--strict" in sys.argv[1:]
    config = json.loads(CONFIG.read_text(encoding="utf-8"))
    try:
        people = contributors(config)
    except (urllib.error.URLError, OSError, ValueError, KeyError) as error:
        message = f"Could not fetch the contributors ({error}); keeping {OUTPUT}."
        if strict or not OUTPUT.exists():
            sys.exit(message)
        # A GitHub Actions annotation where it runs there; a plain line elsewhere.
        print(("::warning::" if os.environ.get("GITHUB_ACTIONS") else "warning: ") + message)
        return
    if not people:
        sys.exit("GitHub listed no contributors; keeping " + str(OUTPUT) + ".")
    text = json.dumps({"contributors": people}, ensure_ascii=False, indent=1) + "\n"
    if OUTPUT.exists() and OUTPUT.read_text(encoding="utf-8") == text:
        print(f"{OUTPUT}: {len(people)} contributors, unchanged.")
        return
    OUTPUT.write_text(text, encoding="utf-8", newline="\n")
    print(f"{OUTPUT}: {len(people)} contributors: " + ", ".join(p["login"] for p in people))


if __name__ == "__main__":
    main()
