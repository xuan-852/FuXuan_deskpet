"""Extract the original R51 activity chooser and its selected offers for an offline comparison."""
import argparse
from hashlib import sha256
from pathlib import Path
import re
import subprocess


ROOT = Path(__file__).resolve().parents[2]
R51_COMMIT = "03de2bf8c654c4170fbc7b6a30254c976b217999"
PROFILE = "StreamingAssets/Profiles/r51.yaml"
CORE = ("Scripts/Soul/Activity47.cs", "Scripts/Soul/Activity47Contracts.cs",
        "Scripts/Soul/Activity47Offers.cs")
R48 = "Scripts/FxActivity48.cs"

# Pin the provider bindings and collector ordering as well as the code being compiled.
# A changed original requires reviewing the comparison before updating any digest.
SHA256 = {
    CORE[0]: "e9bc0eb928d472ef418a7db6dc4ac7eea0fde58fce344725b806a02ce87361e5",
    CORE[1]: "7142fee885b5207f8a89e647e7f2f66a310e2d0188344e8444108ff5c3745162",
    CORE[2]: "424a8b0b7169a72958de5f1a8a01435dea2d0c40319cfe58cac14311229e3b21",
    R48: "f9abe89d3ecc042e34a9164c9aa1bf35c3293dcec10923f9a86cd112fee8ff93",
    "Scripts/FxActivity47.cs": "bb918994069f39b0fdd9e86b8df197bbedb1cc0144bd63b44b8040a64d3b9910",
    "Scripts/FxGraph.cs": "9b5cda401c34455198ef5e6dcc7bb6d0c0860f7a554f4f53c8491d5dfbf9a0fa",
    PROFILE: "caf2e6fd72908485857d999297c811bcec5ff2931d70d6c52b99c9645ce0bfb1",
}

# Keep the real Quiet singleton. Activity47.Permitted checks its identity during flow.
OFFERS = {
    "ability.quiet47": "Activity47Offers.Quiet",
    "ability.rest47": "Activity47Offers.Rest",
    "ability.observe47": "Activity47Offers.Observe",
    "ability.room48": "new MakeSpace()",
    "ability.stars48": "new Craft()",
    "ability.stretch47": "Activity47Offers.Stretch",
    "ability.cover47": "Activity47Offers.Cover",
    "ability.ponder48": "new Reflecting()",
}


def original(name):
    # The host adapters evolve in this checkout. Never compare against a
    # moving working tree, nor relax the independent file pins below.
    if name not in SHA256:
        raise ValueError("Unknown baseline file")
    raw = subprocess.check_output(["git", "cat-file", "blob",
        f"{R51_COMMIT}:code/desktop_unity/Assets/{name}"], cwd=ROOT)
    actual = sha256(raw).hexdigest()
    if actual != SHA256[name]:
        raise ValueError(f"R51 baseline changed in {name} (SHA256 {actual})")
    return raw.decode("utf-8-sig")


def extract_offer(source, name):
    # In this pinned source the two members run from Id through the end of
    # the class. The earlier MakeSpace.LeftwardMetres belongs to the host.
    declaration = source.index(f"    public sealed class {name} : IActivity47")
    end = source.index("\n    }", declaration)
    start = source.index("        public string Id => Activity47Ids.", declaration, end)
    members = source[start:end]
    if members.count("public Activity47Offer Offer(") != 1:
        raise ValueError(f"Unexpected R48 offer in {name}")
    return f"    internal sealed class {name} : IActivity47\n    {{\n{members}\n    }}\n"


def generate():
    source = {name: original(name) for name in SHA256}
    selected = re.findall(r"^  - (ability\.[a-z0-9]+)$", source[PROFILE], re.MULTILINE)
    if sorted(selected) != sorted(OFFERS):
        raise ValueError("Unexpected R51 activity providers")
    entries = ",\n                ".join(OFFERS[key] for key in selected)
    providers = "\n".join(extract_offer(source[R48], name)
                          for name in ("Craft", "Reflecting", "MakeSpace"))
    # Activity47.cs supplies the only file-level using directives.
    core = "\n".join(source[name] for name in CORE)
    return f"""#nullable disable
{core}
namespace Oracle
{{
    using FuXuanPet.Soul;

{providers}
    internal static class Baseline
    {{
        internal static FuXuanPet.Soul.Activity47 Create(int seed)
        {{
            var offers = new IActivity47[]
            {{
                {entries}
            }};
            // FxGraph.Collect orders the activity/offer/<Id> ports ordinally.
            System.Array.Sort(offers, (a, b) => string.CompareOrdinal(a.Id, b.Id));
            return new Activity47(seed, offers, spaced: true, continuous: true);
        }}
    }}
}}
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    args = parser.parse_args()
    build = args.build.resolve(strict=True)
    if (build != args.build.absolute() or not build.is_dir()
            or not re.fullmatch(r"next-[a-f0-9]{32}", build.name)
            or not re.fullmatch(r"[0-9]{8}-.+", build.parent.name)
            or build.parent.parent != Path(r"E:\FuXuanLab\scratch")
            or not (build.parent / "MANIFEST.json").is_file()):
        parser.error("Expected an existing Next build directory under a scratch task")
    content = generate().encode("utf-8-sig")
    with (build / "R51Oracle.g.cs").open("xb") as output:
        output.write(content)


if __name__ == "__main__":
    main()
