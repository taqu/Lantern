"""Copy the documented static distribution files declared by release-package.json."""

import argparse
import json
from pathlib import Path
import re
import shutil
from xml.etree import ElementTree


MANIFEST = json.loads(Path(__file__).with_name("release-package.json").read_text(encoding="utf-8"))


def stage(source, destination, runtime):
    for name in MANIFEST["content"]["common"] + MANIFEST["content"][runtime]:
        target = destination / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source / name, target)
        if name in MANIFEST["executable"].get(runtime, ()):
            target.chmod(0o755)

    copy_notices(source, destination)


def copy_notices(source, destination):
    assets = json.loads((source / "src/Lantern.Web/obj/project.assets.json").read_text(encoding="utf-8-sig"))
    dependencies = json.loads((destination / "app/Lantern.Web.deps.json").read_text(encoding="utf-8-sig"))
    notices = destination / "licenses"
    notices.mkdir()
    index = ["# Third-party notices", "", "NuGet and runtime packages present in the published app.", ""]
    for identifier, metadata in sorted(dependencies["libraries"].items()):
        if metadata["type"] == "project":
            continue
        name, version = identifier.removeprefix("runtimepack.").split("/")
        package = next((Path(folder) / name.lower() / version.lower() for folder in assets["packageFolders"]
                        if (Path(folder) / name.lower() / version.lower()).is_dir()), None)
        if package is None:
            raise ValueError(f"Restored NuGet package unavailable for its notices: {identifier}")
        nuspec = next(package.glob("*.nuspec"))
        license_node = ElementTree.parse(nuspec).find(".//{*}license")
        files = {file for file in package.iterdir() if file.is_file() and
                 re.match(r"(?:licen[cs]e|(?:third[ ._-]*party[ ._-]*)?notices?|copying)(?:[ ._-]|$)",
                          file.name, re.IGNORECASE)}
        if license_node is not None and license_node.get("type") == "file" and license_node.text:
            files.add(package / license_node.text)
        links = []
        for file in sorted(files):
            relative = Path(name.lower()) / file.relative_to(package)
            target = notices / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(file, target)
            links.append(f"[{file.name}]({relative.as_posix()})")
        if metadata["type"] == "runtimepack" and len(links) < 2:
            raise ValueError(f"Missing runtime license or third-party notices: {identifier}")
        expression = license_node.text if license_node is not None and license_node.get("type") == "expression" else ""
        license_url = ElementTree.parse(nuspec).findtext(".//{*}licenseUrl")
        reference = ", ".join(filter(None, [expression, *links]))
        if not reference and license_url:
            reference = f"[License]({license_url})"
        index.append(f"- {name} {version}" + (f" ({reference})" if reference else ""))
    (notices / "THIRD-PARTY.md").write_text("\n".join(index) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("destination", type=Path)
    parser.add_argument("runtime", choices=("win-x64", "linux-x64"))
    args = parser.parse_args()
    stage(args.source, args.destination, args.runtime)
