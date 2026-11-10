import csv, io, os

base = os.path.dirname(os.path.abspath(__file__))
out_dir = os.path.join(base, "..", "src", "Namaz.App", "Assets")
os.makedirs(out_dir, exist_ok=True)

countries = {}
with open(os.path.join(base, "countryInfo.txt"), encoding="utf-8") as f:
    for line in f:
        if line.startswith("#"):
            continue
        parts = line.rstrip("\n").split("\t")
        if len(parts) > 4:
            countries[parts[0]] = parts[4]

regions = {}
with open(os.path.join(base, "admin1CodesASCII.txt"), encoding="utf-8") as f:
    for line in f:
        parts = line.rstrip("\n").split("\t")
        if len(parts) >= 2:
            regions[parts[0]] = parts[1]

rows = []
seen = set()
with open(os.path.join(base, "cities15000.txt"), encoding="utf-8") as f:
    for line in f:
        p = line.rstrip("\n").split("\t")
        if len(p) < 18:
            continue
        name, ascii_name, lat, lon, cc, admin1, population, tz = p[1], p[2], p[4], p[5], p[8], p[10], int(p[14] or 0), p[17]
        if not tz or not lat or not lon:
            continue
        display = name.strip()
        key = (display.lower(), cc, admin1)
        if key in seen:
            continue
        seen.add(key)
        region = regions.get(cc + "." + admin1, admin1 or "")
        country = countries.get(cc, cc)
        rows.append((display, region, country, cc, lat, lon, tz, population))

rows.sort(key=lambda r: (r[0].lower(), r[2].lower()))

target = os.path.join(out_dir, "cities.tsv")
with open(target, "w", encoding="utf-8", newline="\n") as f:
    for r in rows:
        f.write("\t".join(str(x).replace("\t", " ") for x in r) + "\n")

print(f"{len(rows)} cities -> {target} ({os.path.getsize(target)/1024/1024:.2f} MB)")
