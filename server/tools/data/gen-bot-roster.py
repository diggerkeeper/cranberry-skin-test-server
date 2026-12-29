#!/usr/bin/env python3
"""Writes Data/Bots/bot-roster.csv: 600 invented regulars. No real player or streamer is named."""
import random
from pathlib import Path

OUT = Path(__file__).resolve().parents[2] / "src/Cranberry.Zone/Data/Bots/bot-roster.csv"
RANKS = {"Bronze": (170, 14), "Silver": (150, 28), "Gold": (130, 44), "Platinum": (80, 60), "Diamond": (50, 78), "Royalty": (20, 93)}
STYLES = {"Rusher": 14, "Hider": 9, "Driver": 5, "Looter": 13, "Ambusher": 9, "ThirdParty": 9, "Steady": 14, "Flanker": 7,
          "Marksman": 3, "EdgeWalker": 6, "Panicker": 8, "Showoff": 3}
A = ("Rusty Silent Dusty Lucky Frozen Broken Crispy Angry Tiny Salty Muddy Sleepy Cosmic Hollow Loose Quiet Wild Toxic Lazy Golden "
     "Neon Bitter Spicy Heavy Sneaky Grumpy Velvet Cheap Rapid Foggy").split()
B = ("Bandit Pickle Wrench Falcon Potato Raider Cactus Badger Toaster Coyote Pigeon Hammer Waffle Goblin Turtle Shovel Moose Barrel "
     "Biscuit Ferret Helmet Lizard Tractor Noodle Magpie Anvil Pepper Bobcat Donkey Lantern").split()
C = ("kzo miru dax vento lum krok zefi nori tavo brix sola pyk juno raff oxo temi vark dilo feng mako").split()


def main():
    rng = random.Random(20171225)
    names, rows = set(), []
    clamp = lambda v: max(2, min(100, round(v)))
    for rank, (count, level) in RANKS.items():
        for _ in range(count):
            while True:
                kind = rng.random()
                a, b, c = rng.choice(A), rng.choice(B), rng.choice(C)
                name = (a + b if kind < .3 else (a + b).lower() + str(rng.randint(1, 99)) if kind < .5 else f"{c}{rng.choice(C)}" if kind < .68
                        else f"{b}_{rng.randint(10, 999)}" if kind < .82 else f"xX{b}Xx" if kind < .86 else f"{c.upper()}{rng.randint(0, 99)}" if kind < .93
                        else f"{b}{rng.choice(['TV', 'HD', 'Jr', '4K', 'FR', 'CN', 'EU'])}")
                if name.lower() not in names and len(name) <= 20:
                    names.add(name.lower())
                    break
            skill = clamp(rng.gauss(level, 7))
            style = rng.choices(list(STYLES), STYLES.values())[0]
            near = lambda centre, spread=15: clamp(rng.gauss(centre, spread))
            bold = near({"Rusher": 88, "Hider": 12, "Panicker": 35, "Ambusher": 45, "ThirdParty": 62, "Flanker": 65}.get(style, 48))
            greed = near(90 if style == "Looter" else 50)
            patience = near({"Rusher": 18, "Hider": 90, "Ambusher": 88, "Steady": 70, "Marksman": 80}.get(style, 48))
            nerves = clamp(rng.gauss(skill * .7 + 25, 14) - (45 if style == "Panicker" else 0))
            reaction = max(300, min(1500, round(rng.gauss(1150 - skill * 7.4, 110))))
            shoes = rng.choices(["runner", "boots", "quiet", "any"], [70, 12, 12 if style in ("Hider", "Ambusher") else 4, 14])[0]
            rows.append([name, rank, skill, style, bold, greed, patience, reaction, nerves, near(skill, 12), near(skill, 14),
                         rng.randint(1, 1_000_000), shoes])
    rng.shuffle(rows)
    lines = ["id,name,rank,skill,style,boldness,greed,patience,reaction_ms,nerves,recoil,moves,look,shoes"]
    lines += [",".join(map(str, [i + 1, *row])) for i, row in enumerate(rows)]
    OUT.write_text("\ufeff" + "\r\n".join(lines) + "\r\n", encoding="utf-8", newline="")
    print(f"{OUT}: {len(rows)} people")


if __name__ == "__main__":
    main()
