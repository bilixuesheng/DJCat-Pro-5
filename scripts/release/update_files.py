"""列出增量更新包里装什么，并写好说明这一版全部文件的 files.txt。

用法：python scripts/release/update_files.py <程序目录> [上一版的 update.zip]

files.txt 写进程序目录，要打进增量包的相对路径写到标准输出、一行一个，直接交给 7z。
装的是每版都变的主程序和更新器，加上和上一版相比变了的文件；没有上一版可比时只有前两个，
别的文件变了的话客户端会改下完整的 ZIP。
"""

import hashlib
import sys
import zipfile
from pathlib import Path

FILES_NAME = "files.txt"
ALWAYS = ("djcat.exe", "updater.exe")


def updateFiles(root: Path, previous: Path | None = None) -> list[str]:
    listing = root / FILES_NAME
    listing.unlink(missing_ok=True)
    lines = {
        path.relative_to(root).as_posix(): hashlib.sha256(path.read_bytes()).hexdigest()
        for path in sorted(root.rglob("*"))
        if path.is_file()
    }
    lines = {name: f"{sha256}  {name}" for name, sha256 in lines.items()}
    known = set(lines.values())
    if previous is not None:
        with zipfile.ZipFile(previous) as archive:
            known = set(archive.read(FILES_NAME).decode("utf-8").splitlines())
    listing.write_text("\n".join(lines.values()) + "\n", encoding="utf-8", newline="\n")
    changed = [name for name, line in lines.items() if line not in known]
    return [*ALWAYS, *(name for name in changed if name not in ALWAYS), FILES_NAME]


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    folder, *previous = map(Path, sys.argv[1:])
    print("\n".join(updateFiles(folder, *previous)))
