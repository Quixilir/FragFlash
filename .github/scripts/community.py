"""Checks, publishes and removes community kits. Run by .github/workflows/community.yml.

Everything in an issue comes from strangers: it is only handled as data, never run,
and never becomes part of a command.
"""
import hashlib
import io
import json
import os
import re
import sys
import urllib.request
import zipfile

MAX_ZIP = 25 * 1024 * 1024
MAX_UNPACKED = 200 * 1024 * 1024
MAX_FILES = 100
MAX_COVER = 2 * 1024 * 1024
AUDIO = (".mp3", ".wav", ".m4a", ".aac", ".wma", ".flac")
IMAGES = (".png", ".jpg", ".jpeg", ".bmp")
ATTACHMENT = re.compile(r"https://github\.com/user-attachments/files/\d+/[A-Za-z0-9._%-]+\.zip", re.I)
RESULT = "community-result.txt"


class Problem(Exception):
    """Something to tell the person about."""


def fields(body):
    """Reads the answers of an issue form."""
    found = {}
    parts = re.split(r"^### (.+?)[ \t]*$", (body or "").replace("\r", ""), flags=re.M)
    for name, value in zip(parts[1::2], parts[2::2]):
        value = value.strip()
        found.setdefault(name.strip(), "" if value == "_No response_" else value)
    return found


def plain(text, limit):
    """One line without control characters."""
    text = " ".join("".join(c if c.isprintable() else " " for c in text or "").split())
    return text[:limit].strip()


def quoted(text):
    """Safe in a comment: no links, mentions or formatting."""
    return "`" + (text or "-").replace("`", "'") + "`"


def download(url):
    with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "FragFlash"}), timeout=120) as response:
        data = response.read(MAX_ZIP + 1)
    if len(data) > MAX_ZIP:
        raise Problem("The ZIP is larger than 25 MB.")
    return data


def inspect(data):
    """Returns the kit's description, its audio files and its picture."""
    try:
        archive = zipfile.ZipFile(io.BytesIO(data))
        entries = [entry for entry in archive.infolist() if not entry.filename.endswith("/")]
        if len(entries) > MAX_FILES:
            raise Problem("The ZIP contains too many files.")
        if sum(entry.file_size for entry in entries) > MAX_UNPACKED:
            raise Problem("The ZIP unpacks to more than 200 MB.")
        audio, images = {}, {}
        for entry in entries:
            if entry.filename == "kit.json":
                continue
            name = re.split(r"[/\\]", entry.filename)[-1]
            extension = os.path.splitext(name)[1].lower()
            if extension in AUDIO:
                audio[name] = entry
            elif extension in IMAGES:
                images[name] = entry
            else:
                raise Problem("The ZIP contains a file that does not belong in a kit: " + quoted(plain(name, 80)))
        try:
            description = archive.getinfo("kit.json")
        except KeyError:
            raise Problem("This ZIP is not a FragFlash kit. Use the share button on the Music kits page to make it.")
        if description.file_size > 1024 * 1024:
            raise Problem("The kit description is too large.")
        kit = json.loads(archive.read(description).decode("utf-8-sig"))
        if not isinstance(kit, dict) or not isinstance(kit.get("Tracks"), dict):
            raise Problem("Open the kit in FragFlash and export it again. This is an older format.")
        if not audio:
            raise Problem("The kit has no music.")
        # Also finds damaged files.
        if archive.testzip() is not None:
            raise Problem("The ZIP is damaged.")
        cover = None
        entry = images.get(kit.get("Artwork") if isinstance(kit.get("Artwork"), str) else None)
        if entry is not None and entry.file_size <= MAX_COVER:
            picture = archive.read(entry)
            if picture.startswith(b"\x89PNG"):
                cover = (".png", picture)
            elif picture.startswith(b"\xff\xd8"):
                cover = (".jpg", picture)
        return sorted(audio), cover
    except (zipfile.BadZipFile, ValueError, RuntimeError, NotImplementedError, EOFError, OSError):
        raise Problem("The ZIP could not be read.")


def read_submission(issue):
    answers = fields(issue.get("body"))
    entry = {
        "Name": plain(answers.get("Kit name"), 60),
        "Author": plain(answers.get("Made by"), 40),
        "Description": plain(answers.get("Description"), 200),
        "License": plain(answers.get("License"), 40),
        "Credits": plain(answers.get("Credits and sources"), 1000),
    }
    for name in ("Name", "Author", "License"):
        if not entry[name]:
            raise Problem("The form is not complete. Edit the issue and fill in every field.")
    if not re.search(r"^- \[x\]", answers.get("Rights", ""), re.I | re.M):
        raise Problem("The box about the rights is not ticked.")
    links = set(ATTACHMENT.findall(answers.get("Kit ZIP", "")))
    if len(links) != 1:
        raise Problem("Drag exactly one ZIP into the field **Kit ZIP**.")
    data = download(links.pop())
    audio, cover = inspect(data)
    entry.update(Size=len(data), Sha256=hashlib.sha256(data).hexdigest(), Tracks=len(audio), Issue=issue["number"])
    return entry, data, audio, cover


def code_of(entry):
    """Belongs to these exact answers and this exact file, so a later edit needs a new approval."""
    return hashlib.sha256(json.dumps(entry, sort_keys=True).encode()).hexdigest()[:10]


def check(issue, owner):
    try:
        entry, _, audio, cover = read_submission(issue)
    except Problem as problem:
        return "This kit cannot be used yet. {}\n\nEdit the issue to fix it, and it is checked again.".format(problem)
    lines = ["Thank you! The ZIP is fine. A person now looks at the music and its license before it appears in FragFlash.", ""]
    lines += ["- {}: {}".format(name, quoted(entry[name])) for name in ("Name", "Author", "Description", "License", "Credits")]
    lines += ["- Picture: " + ("yes" if cover else "none that can be shown"), "- Music, {:.1f} MB:".format(entry["Size"] / 1048576)]
    lines += ["  - " + quoted(plain(name, 100)) for name in audio]
    lines += ["", "**For @{}:** listen to every track and check the license. To publish exactly this version, answer:".format(owner),
              "", "```", "/approve " + code_of(entry), "```", "", "To refuse it, close the issue."]
    return "\n".join(lines)


def load(folder):
    try:
        with open(os.path.join(folder, "index.json"), encoding="utf-8") as file:
            return json.load(file)["Kits"]
    except FileNotFoundError:
        return []


def save(folder, kits):
    os.makedirs(folder, exist_ok=True)
    with open(os.path.join(folder, "index.json"), "w", encoding="utf-8", newline="\n") as file:
        json.dump({"Kits": kits}, file, indent=1, ensure_ascii=False)


def delete(folder, kit):
    for path in ("kits/" + kit["Id"] + ".zip", "covers/" + kit["Cover"] if kit["Cover"] else None):
        if path and os.path.exists(os.path.join(folder, path)):
            os.remove(os.path.join(folder, path))


def approve(folder, issue, code):
    entry, data, _, cover = read_submission(issue)
    if code != code_of(entry):
        raise Problem("Nothing was published. The code does not belong to the current version of this kit. "
                      "Use the code from the newest check, after looking at the kit again.")
    # A new version of a kit replaces the old one.
    kits = load(folder)
    for old in [kit for kit in kits if kit["Issue"] == issue["number"]]:
        delete(folder, old)
        kits.remove(old)
    slug = re.sub(r"[^a-z0-9]+", "-", entry["Name"].lower()).strip("-")[:50] or "kit"
    kit_id = "{}-{}".format(slug, issue["number"])
    entry.update(Id=kit_id, Cover=kit_id + cover[0] if cover else "")
    for path, content in (("kits/" + kit_id + ".zip", data), ("covers/" + entry["Cover"], cover[1] if cover else None)):
        if content is not None:
            path = os.path.join(folder, path)
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as file:
                file.write(content)
    save(folder, [entry] + kits)
    return "Published. {} appears on the Community page within a few minutes.".format(quoted(entry["Name"]))


def remove(folder, issue, kit_id):
    kits = load(folder)
    found = [kit for kit in kits if (kit["Id"] == kit_id if kit_id else kit["Issue"] == issue["number"])]
    if not found:
        raise Problem("No published kit was found. In a report, write the kit too, for example `/remove neon-overclock-12`.")
    for kit in found:
        delete(folder, kit)
        kits.remove(kit)
    save(folder, kits)
    return "Removed: " + ", ".join(quoted(kit["Id"]) for kit in found) + ". It disappears from FragFlash within a few minutes."


def command(folder, issue, text):
    words = text.split()
    if words[0] == "/approve" and len(words) == 2:
        return approve(folder, issue, words[1])
    if words[0] == "/remove" and len(words) <= 2:
        return remove(folder, issue, words[1] if len(words) == 2 else None)
    raise Problem("Write `/approve CODE`, with the code from the check, or `/remove`.")


def comment(issue, text):
    url = "https://api.github.com/repos/{}/issues/{}/comments".format(os.environ["GITHUB_REPOSITORY"], issue["number"])
    request = urllib.request.Request(url, json.dumps({"body": text}).encode(), {
        "Authorization": "Bearer " + os.environ["GITHUB_TOKEN"],
        "Accept": "application/vnd.github+json", "Content-Type": "application/json", "User-Agent": "FragFlash"})
    urllib.request.urlopen(request, timeout=30).close()


def main():
    with open(os.environ["GITHUB_EVENT_PATH"], encoding="utf-8") as file:
        event = json.load(file)
    issue = event["issue"]
    if sys.argv[1] == "check":
        comment(issue, check(issue, os.environ["GITHUB_REPOSITORY_OWNER"]))
    elif sys.argv[1] == "command":
        try:
            result = command(sys.argv[2], issue, event["comment"]["body"])
        except Problem as problem:
            comment(issue, str(problem))
            sys.exit(1)
        with open(RESULT, "w", encoding="utf-8") as file:
            file.write(result)
    else:
        # Only after the kits were saved.
        with open(RESULT, encoding="utf-8") as file:
            comment(issue, file.read())


if __name__ == "__main__":
    main()
