"""A garden pavilion built in the open editor: terrace, balustrade, columns, curtains, dome and furniture.

Start GoPrevis, then run this file with the Python that get_python_environment reports:

    python pavilion.py                         builds into the open project
    python pavilion.py --new D:/set/Pavilion.goprevis     builds into a new empty project
    python pavilion.py --save D:/set/Pavilion.goprevis    saves the open project under this name
    python pavilion.py --dome 0.35             the same set with a dome 35 cm higher

Run it again after changing a number. Only the parts that differ are written, and what you moved,
painted or framed by hand in the meantime stays.
"""
import argparse
from pathlib import Path

from goprevis import arc, around, box, connect, cylinder, dome, lathe, loft, oval, sphere, stairs, sweep


def pavilion(b, higher=0.0):
    cream = b.material("Marble", "#f0d9b5")
    gold = b.material("Gold", "#f0b750")
    terracotta = b.material("Terracotta", "#dcb890")
    garnet = b.material("Garnet", "#a22c44")
    teal = b.material("Teal", "#2f7776")
    oak = b.material("Oak", "#8c5428")

    # Terrace. Its floor is Y = 0, so the editor's ground goes under it.
    b.ground(height=-0.75)
    b.light(studio=True)
    with b.group("Terrace"):
        b.add("Terrace", cylinder(4.68, 0.6), terracotta, at=(0, -0.75, 0))
        b.add("Paving", cylinder(4.75, 0.15, bevel=0.03, sides=96), cream, at=(0, -0.15, 0))
        b.add("Steps", stairs(4, 3.2, 0.1875, 0.32), cream, at=(0, -0.75, 5.75))

        # Balustrade: an arc that leaves the way in from the steps open.
        gap = 22
        ring = dict(start=gap, sweep=360 - 2 * gap)
        for name, y in ("Plinth", 0), ("Handrail", 0.84):
            b.add(name, sweep([(-0.13, 0), (0.13, 0), (0.15, 0.09), (0.1, 0.14), (-0.1, 0.14), (-0.15, 0.09)], arc(4.5, y=y, sides=96, **ring)), cream)
        baluster = lathe([(0, 0.13), (0.1, 0.13), (0.11, 0.2), (0.055, 0.28), (0.042, 0.42), (0.105, 0.59), (0.09, 0.69), (0.053, 0.76), (0.094, 0.85), (0, 0.85)], sides=16)
        b.add("Balusters", baluster.repeat(around(65, 4.5, skip=range(0, 65, 8), **ring)), cream)
        post = box(0.36, 0.2, 0.36, bevel=0.02) + box(0.28, 0.75, 0.28).moved(y=0.2) + box(0.38, 0.1, 0.38, bevel=0.02).moved(y=0.95)
        b.add("Posts", post.repeat(around(9, 4.5, **ring)), terracotta)
        b.add("Pinecones", lathe([(0, 1.05), (0.14, 1.05), (0.09, 1.1), (0.12, 1.16), (0.08, 1.26), (0, 1.34)], sides=24).repeat(around(9, 4.5, **ring)), gold)

    corners = [(x, 0, z) for z in (1.83, -1.83) for x in (-1.32, 1.32)]
    with b.group("Structure"):
        # A separate object on every place, so each column can be moved or painted. They share one model.
        column = lathe([(0, 0), (0.29, 0), (0.29, 0.13), (0.23, 0.23), (0.18, 0.34), (0.15, 4.07), (0.23, 4.26), (0.3, 4.36), (0.3, 4.42), (0, 4.42)])
        b.add("Column", column, cream, places=corners)
        b.add("Capital", lathe([(0.16, 4.12), (0.205, 4.12), (0.205, 4.2), (0.16, 4.2), (0.16, 4.12)]), gold, places=corners)

    with b.group("Roof"):
        b.add("Cornice", cylinder(2.42, 0.5, sides=96), teal, at=(0, 4.39, 0))
        b.add("Cornice bands", cylinder(2.45, 0.07, bevel=0.03, sides=96).repeat([(0, y, 0) for y in (4.38, 4.52, 4.7, 4.83)]), gold)
        # The dome stands on the cornice, so its lower ring stays when the height changes.
        b.add("Dome", dome(2.24, 1.5 + higher, ribs=24, rib_depth=0.03, sides=192, rings=23), gold, at=(0, 4.88, 0))
        b.add("Finial", lathe([(0, 0), (0.26, 0), (0.21, 0.09), (0.085, 0.13), (0.15, 0.24), (0.065, 0.35), (0, 0.61)]), gold)
        # The editor keeps the finial 5 cm in the top of the dome, also when somebody drags the height in Properties.
        b.follow("Finial", "Dome", "top", offset=-0.05)

    with b.group("Textiles"):
        tie = 1.24
        pleats = dict(ribs=12, rib_depth=0.14, sides=96)
        curtain = loft([oval(0.36, y=0.03, **pleats), oval(0.3, y=0.4, **pleats), oval(0.14, y=tie, **pleats), oval(0.22, y=2.5, **pleats), oval(0.5, y=4.4, **pleats)], steps=8)
        hung = [(x * 0.8, 0, z * 0.82) for x, _, z in corners]
        b.add("Curtain", curtain, cream, places=hung)
        b.add("Silk tie", cylinder(0.175, 0.1, bevel=0.03, sides=32), gold, places=[(x, tie - 0.05, z) for x, _, z in hung])
        b.add("Carpet border", box(3.25, 0.02, 3.53), gold)
        b.add("Carpet", box(3.05, 0.035, 3.33), garnet)
        canopy = dict(ribs=16, rib_depth=0.04, sides=128)
        b.add("Canopy", loft([oval(1.47, 0.92, 0, **canopy), oval(0.86, 0.54, 0.1, **canopy), oval(0.35, 0.22, 0.3, **canopy), oval(0.03, 0.02, 0.62, **canopy)], steps=6), cream, at=(0, 2.33, -0.54))
        b.add("Canopy cord", cylinder(0.017, 1.5, sides=8), gold, at=(0, 2.9, -0.54))

    with b.group("Furniture"):
        b.add("Divan", box(2.46, 0.39, 1.05, bevel=0.05), oak, at=(0, 0.035, -0.57))
        b.add("Mattress", box(2.34, 0.23, 1.0, bevel=0.09), terracotta, at=(0, 0.39, -0.55))
        b.add("Backrest", box(2.43, 0.9, 0.22, bevel=0.07), oak, at=(0, 0.35, -1.05))
        b.add("Armrest", box(0.3, 0.42, 1.06, bevel=0.12), gold, places=[(-1.13, 0.4, -0.57), (1.13, 0.4, -0.57)])
        for i, color in enumerate((garnet, gold, cream, gold, garnet)):
            b.add(f"Cushion {i + 1}", box(0.44, 0.44, 0.2, bevel=0.1), color, at=((i - 2) * 0.41, 0.6, -0.8), turn=(-14, 0, 0))
        b.add("Table", lathe([(0, 0), (0.28, 0), (0.28, 0.06), (0.1, 0.1), (0.07, 0.25), (0.2, 0.46), (0.49, 0.46), (0.49, 0.52), (0, 0.52)]), oak, at=(-0.68, 0.035, 0.71))
        b.add("Cup", lathe([(0, 0), (0.05, 0), (0.09, 0.14), (0.078, 0.14), (0.042, 0.025), (0, 0.025)], sides=32), cream, at=(-0.68, 0.555, 0.71))
        b.add("Fruit", sphere(0.05, 20, 12).repeat([(-0.45, 0.555, 0.75), (-0.4, 0.555, 0.66), (-0.5, 0.555, 0.63)]), garnet)

    b.camera("Front", (0, 1.9, 15), target=(0, 2.7, 0), lens=35)
    b.camera("From above", (9.5, 9, 11), target=(0, 2.2, 0), lens=35)
    b.camera("From the divan", (1.05, 1.66, 4.4), target=(-0.1, 1.3, -0.4), lens=28)


if __name__ == "__main__":
    options = argparse.ArgumentParser(description="Build the pavilion in the open GoPrevis project.")
    options.add_argument("--dome", type=float, default=0, help="metres added to the height of the dome")
    options.add_argument("--new", help="start an empty project in this new .goprevis file")
    options.add_argument("--save", help="save the project to this .goprevis file")
    options.add_argument("--pictures", help="folder for a picture from every camera")
    options.add_argument("--pid", type=int, help="process of the editor, when several are open")
    options = options.parse_args()

    editor = connect(pid=options.pid, wait=20)
    if options.new:
        editor.new(options.new)
    with editor.build("Pavilion") as b:
        pavilion(b, options.dome)
    print(b.result)
    if options.new or options.save:
        print("Saved", editor.save(options.save))
    if options.pictures:
        for camera in editor.scene(limit=1)["cameras"]:
            if camera["id"].startswith("Pavilion."):
                print("Picture", editor.preview(Path(options.pictures) / f"{camera['name']}.png", camera["id"]))
