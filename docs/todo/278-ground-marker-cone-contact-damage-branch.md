## Problem

The `+0x98 & 0x400` (cone) branch of `gDrawGroundMarker` is not ported: retail applies cone contact
damage from the node's placement basis instead of drawing the flat marker. Carried from todo 252
item 6 `## Open` (a); this entry takes that branch out of 252 so it can be delivered alone.

## Evidence

- C: `src/game/renderer-scene/gDrawGroundMarker.c:95-107` — `if (e->unk98 & 0x400)` resolves
  `base = gResolveNodeTransform(...)`, picks `gSinCos(0x100)` when `+0x98 & 0x200` else
  `gSinCos(0x200)`, and calls `gApplyConeContactDamage(base + 0x24, e->unk20->unk2E,
  (unk12 + unk70 [*2 if +0x98 & 0x10]) << 4, unk12 << 4, base + 0x18 (axis), cosine, owner)`. The flat
  branch is `:108-137`.
- The axis `base + 0x18` comes from the node placement built in `gBuildNodePlacement.c:283-303`
  (record `+0x3C`/`+0x3E` from `rot_b` at `:90-123` rotated by the owner block); the port's node
  does not keep that row (todo 252 `## Open` (a)).
- Port: `src/FutureCop.View/LevelSceneEnemyVisuals.cs:257-275` (`DrawGroundMarker`) is the flat
  branch only; it returns early on `Flags & 0x400` at `:269` (`:95` of the C), based on the
  historical unreachability assumption, which is not established by the evidence below.
- Census (from 252, re-measured below): 28 of 590 shipped kind-0x5C records set `+0x52` bit `0x400`,
  e.g. row-1 `0x6B` (`+0x2E = 50`); 252 states no weapon-reachable column takes the branch.
  Reachability through non-weapon owners (enemy/scripted cell events) is the unpinned part.

## Task

Re-measure the census and find a shipped producer that reaches a `0x400` node. If one exists, keep the
placement row `base+0x18` on the node and port the cone branch with `gApplyConeContactDamage` through
the existing contact-damage path. If none exists, record the negative census with its command and stop.

## Status

### Investigation at base `4a190bb1` (package `pkg/1222`)

**Open; historical global dead-code and exclusivity conclusions are not established.** No
production change is claimed. The evidence checkout was clean at
`76bbd148d7ffcbe195079bd9cd1d5aed738f094f`. The following are three separate verdicts, not a
claim that a live cone hit was observed:

1. **Player beam impact: positive shipped-data candidates, live reachability unproved.**
   `gWeaponFireDispatch.c:271-274` passes `def+0x0C` to `gAttachPartEffect`;
   `gAttachPartEffect.c:239-256` selects the bank, spawns descriptor `+0x0F` and stores `+0x0E`
   in node `+0x1E`. `gGetEntitySpawnBank.c:42-51` selects row 1 for a player kind 1 or 0x12.
   The 28 action-0x11 weapon halves in 14 archives split evenly between `(impact, attachment)`
   `(0x66,0x64)` and `(0x6B,0x69)`. For weapon id `0x12`, `CW/M1A1.MIS`, `CW/M3B.MIS` and
   `CW/UN.MIS` each have row-1 `0x69` installed as kind `0x57` and row-1 `0x6B` installed as a
   flagged kind `0x5C`. `CW/M4A1.MIS` has flagged `0x6B`, but `0x69` is kind `0x59`, not `0x57`.
   `gHandleBeamSweepEffect.c:97-121` invokes the sweep only for kind `0x57`;
   `gSweepBeamSegments.c:220-280,289-325` requires segment/raycast or collision conditions, and
   `gSpawnBeamContactImpact.c:89-101` also has a countdown. Both consumers pass `+0x1E` and the
   selected row into `gSpawnTypeAtOwner`; `gSpawnTypeAtOwner.c:79-94` can reject/defer a spawn.
   The scan does **not** establish weapon selection, successful attachment, a hit, successful
   impact spawn, marker update or cone damage. `gFireEntityWeapon.c:346-358` and
   `gAttachNearPlayerEffect.c:247-255` are another descriptor path, not evidence that all callers
   are covered. Thus the old statement that weapon-reachable columns cannot select the cone must
   not be used as a settled verdict.

2. **Debris: record-field census measured; runtime bank and exclusion unconfirmed.**
   `gSpawnObjectFromTable.c:328-330` dispatches kind `0x5A` to
   `gCreateMeshFractureEntity.c:97-113`, which copies source byte `+0x34` to owner byte `+0x64`.
   `gRemoveExpiredDebrisNodes.c:104-119` uses that column only after expiry, the live-node gate,
   and nonzero `+0x64`; bank is `(owner+0x10 >> 1) & 1`. `gInitSpawnMotionState.c:117-119`
   initializes `+0x10` to zero, while `gSpawnObjectFromTable.c:347-350` calls
   `gApplySpawnTypeFlags.c:38-43` to OR runtime cell flags, then ORs bit 1 for row 1. The cell
   flag is mutable (`gOrGridCellFlags.c:32-35`); source byte `+0x4A` instead initializes
   `owner+0x7B`, not the bank. `gUpdateDebrisOwners.c:99-109` further gates the consumer on
   owner flags. Across the 15 archives the scan measured 473 raw and 473 installed kind-0x5A
   records. Source `+0x34` histogram (hex value: count): `00:301, 04:29, 09:1, 11:14, 4E:14,
   55:14, 5B:14, 8A:28, 8B:14, 9A:14, B9:14, BB:14, E7:1, E9:1`; neither `43` nor `6B`
   appears. This is a static source-byte observation, **not** an exhaustive runtime-writer or
   dynamic-bank proof. The executable-byte alias/overlapping-store audit and an authorized
   independent disproof remain outstanding; no global debris exclusion is asserted.

3. **Earlier row-1 producer census: partially reproduced, not exhaustive.** The new census test
   remeasures 590 kind-0x5C records, 28 flagged and 6 last-record-wins flagged slots, matching
   the earlier result. It also measures 175 installed row-1 kind-0x58 records: their `(child,
   +0x1A)` pairs are `(00,00):93, (05,00):14, (7B,00):14, (7D,00):14, (85,00):14,
   (87,00):14, (C9,00):10, (EC,00):1, (FF,00):1`. For weapon halves, action `0x0F`
   attachment columns `AA/AF` and action `0x11` attachment columns `64/69` were reproduced in
   14 archives; the separate action `0x11` impact values above were missing from the historical
   list. The earlier `gStepBurstProjectileMotion.c:173-174` claim is **not** re-confirmed:
   `gInitLinkedProjectile.c:114-125` reads a runtime template byte, and the actual template
   producers/aliases need audit. The zero-`+0x0F` attachment assertion and the old global
   `gGetEntitySpawnBank` ownership/exclusivity assertions also remain unverified. The historical
   table below is retained for provenance, not as a complete list.

The new `GroundMarkerConeCensusTests` is a shipped-record/data cross-check using
`EnemySpawnTable.ScanBankRecords` and `WeaponCatalog.BuildRegistry`, not a production-path hit
fixture or independent verification of the retail loader. Both the C# scan and the separate
Python scan below use aligned `TCAt` candidate scans and last-record-wins; the real loader's
stream boundaries/runtime replacements remain to be verified. Test results on restored files:

```sh
export PATH=/home/kai-luni/.dotnet:$PATH
export FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC="$PWD/build/disc/files" FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"
dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental
# exit 0
for class in GroundMarkerConeCensusTests RadialContactDamageTests CellEventConsumptionTests; do
    dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~$class"
    rc=$?
    printf '%s exit=%s\n' "$class" "$rc"
done
```

Exit / Failed / Passed / Skipped: `GroundMarkerConeCensusTests` `0 / 0 / 2 / 0`;
`RadialContactDamageTests` `0 / 0 / 11 / 0`; `CellEventConsumptionTests` `0 / 0 / 9 / 0`.
Mutation: change only expected `CW/UN.MIS:12:6B` to `:6A`; rebuild `--no-incremental` exit 0,
then the census filter exits 1 with Failed 1 / Passed 1 / Skipped 0 on the expected set.
Test-file SHA-256 original/restored `591003559f9e8a39dc69d5c657761295242856a1433c6a17e94f87012f28ae40`,
mutant `ff8a7b8b60890d4493615c80c86484a12eb9e2f30e19bb526cafe67567d916bd`.
Restoration was followed by the `--no-incremental` build and passing tests above. This tests
census sensitivity only, not a production cone fix. Full Retail and asset-free CI remain lead-owned.

### Previous partial re-verification (base `87727b4`)

Partial re-verification on branch `task/1220-278` at base
`87727b4efbb3f2eccd36a5d46d38321bb657c2e1` (2026-12-20): the port still returns before cone
contact damage at `src/FutureCop.View/LevelSceneEnemyVisuals.cs:257-275`, specifically `:269`;
no production change is claimed. The shipped-record census was initially not re-measured
(execution of its Python scan was blocked by the tool approval channel); it has since been
re-measured at this head on 2026-12-20 — see the dated census paragraph below, which reproduces
the earlier counts exactly. The global unreachability conclusion below remains historical and
only partially re-verified at this head. No mutation was armed because no production code is
claimed to change; red counts and restoration hashes do not apply.

Reachability searches performed at this head (the C evidence checkout was clean at
`76bbd148d7ffcbe195079bd9cd1d5aed738f094f`):

```sh
# In the port checkout:
git grep -n 'ApplyConeContactDamage' -- src
git grep -n -E 'DrawGroundMarker|AddCellEventNode|AdvanceEnemyMuzzleEffects|SpawnCellEvent|OnCellEventNode|ScanBankRecords' -- src/FutureCop.View/LevelSceneEnemyVisuals.cs src/FutureCop.View/LevelWeapons.cs src/FutureCop.View/LevelScene.cs src/FutureCop.Game/EnemySpawnTable.cs
git grep -n '0x400' -- src/FutureCop.View/LevelSceneEnemyVisuals.cs
# In the C evidence checkout:
git grep -n 'gSpawnTypeAtOwner(' -- src/game
git grep -n 'gGetEntitySpawnBank(' -- src/game
git grep -n -E '(node|tgt)->unk1E' -- src/game
```

The first grep returned 5 textual lines in 2 port files: 2 declarations at
`src/FutureCop.Game/RadialContactDamage.cs:212-220` and `:223-231`, 3 comments, and **0 call
sites**. The marker `0x400` grep returned 3 lines: 2 comments and the early return. The C greps
returned 58, 25, and 6 textual lines respectively, including declarations and comments. In particular,
the old row-1 site list is not exhaustive: `gSpawnBeamContactImpact.c:99-101` and
`gSweepBeamSegments.c:323-325` use `gGetEntitySpawnBank` and a data-driven `+0x1E` column;
`gAttachPartEffect.c:252-256` and `gAttachNearPlayerEffect.c:254-256` initialize that column from
effect `+0x0E`. The player-owned inputs and debris-owner lane need independent retail-data
reachability verification before claiming that **every** shipped producer is excluded.

The port path checked at this head is `src/FutureCop.View/LevelWeapons.cs:485-489`,
`:863-899` -> `src/FutureCop.View/LevelScene.cs:568` ->
`src/FutureCop.View/LevelSceneEnemyVisuals.cs:228-233`, `:183-217`, `:257-275`.
The effect constructor reads flags at `src/FutureCop.View/BeamGeometry.cs:748-779`; the class
ends at `:931` and does not retain the placement-basis row. The scan implementation is
`src/FutureCop.Game/EnemySpawnTable.cs:72-93`.

Build and filtered tests used the retail fixture with:

```sh
export PATH=/home/kai-luni/.dotnet:$PATH
export FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC="$PWD/build/disc/files" FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"
dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1
for class in CellEventConsumptionTests RadialContactDamageTests RadialContactDamageGoldenTests MuzzleEffectGeometryTests DomePatchShadedDrawTests; do
    dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~$class"
    rc=$?
    printf '%s exit=%s\n' "$class" "$rc"
done
```

Build exit `0` (27 warnings, 0 errors). Results, exit / Failed / Passed / Skipped:

- `CellEventConsumptionTests`: `0 / 0 / 9 / 0`
- `RadialContactDamageTests`: `0 / 0 / 11 / 0`
- `RadialContactDamageGoldenTests`: `0 / 0 / 58 / 0`
- `MuzzleEffectGeometryTests`: `0 / 0 / 8 / 0`
- `DomePatchShadedDrawTests`: `0 / 0 / 1 / 0`

These filtered tests cover related paths, not a shipped cone producer; they do not replace the
census, the missing data-driven reachability proof, the lead-owned unfiltered Retail suite, or
asset-free CI. The census code and its prior output are retained below; the rerun at this head is
recorded in the dated census paragraph that follows.

### Census re-measurement (base `87727b4`, 2026-12-20 follow-up)

The shipped-record census was re-run at this head on 2026-12-20 with terminal `python3` (a heredoc
executing the exact scan script retained in the Census section below, run from the repository root
over the retail disc fixture `build/disc/files`). Measured output, identical to the historical
base-`57aec567` measurement:

`590 28 6 [('CW/M1A1.MIS', 1, '0x6b'), ('CW/M3B.MIS', 1, '0x6b'), ('CW/M4A1.MIS', 1, '0x43'), ('CW/M4A1.MIS', 1, '0x6b'), ('CW/UN.MIS', 1, '0x43'), ('CW/UN.MIS', 1, '0x6b')]`

A second scan at the same head re-confirmed the breakdown: 15 mission archives, 14 containing
spawn records; 590 kind-0x5C records (row 0: 182, 0 flagged; row 1: 408, 28 flagged); installed
flagged columns `0x6B` (`+0x2E = 50`, `+0x4C = 2048`, `+0x3A = 0`, `+0x52 = 0x0400`) and `0x43`
(`+0x2E = 0`, `+0x4C = 1228`, `+0x3A = 0`, `+0x52 = 0x0400`); player weapon columns `0xAA` and
`0xAF` both `+0x52 = 0x01C2`; `CW/M3A.MIS` row-1 `0x64` is kind `0x5B` with child `0x43`. The
census counts are therefore verified at this head; the reachability verdicts built on them remain
as stated in Open.

### Earlier Status (base `57aec567`, historical)

Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c` (2026-12-18): **settled — no shipped
producer reaches a `0x400` node, and the cone branch stays unported (dead code). No code change
made.**

Because this is a settlement-only entry (no code change claimed needed), no witness mutation was
applied (`src/` and `tests/` are unchanged from `57aec567601781c6632155bc98def38c4e918e5c`); the
strongest quoted evidence (census, code-side citations, reachability, and covering asset tests) was
re-measured at this base.

### Census (re-measured at base `57aec567`, rows 0 and 1 of every shipped mission archive)

Command (python3 over the retail disc fixture `build/disc/files`, the same `tACT` scan as
`EnemySpawnTable.ScanBankRecords`, `0x56` chunks switching the row, record kind at payload `+0x04`,
column at `+0x14`, `+0x52` as a `u16`):

```python
import struct,glob,os
root='build/disc/files'
def allrecs(data):
    out=[];active=0
    for p in range(0,len(data)-12,4):
        if data[p:p+4]!=b'TCAt':continue
        ln=struct.unpack_from('<I',data,p+4)[0]
        if ln<0x18 or p+ln>len(data):continue
        d=data[p+8:p+ln]; t=d[4]
        if t==0x56: active=struct.unpack_from('<I',d,0x14)[0];continue
        if not (0x57<=t<=0x5E):continue
        out.append((active,d[0x14],t,d))
    return out
raw5c=raw400=0;inst400=[]
for f in sorted(glob.glob(root+'/*/*.MIS')):
    inst={}
    for row,col,t,d in allrecs(open(f,'rb').read()):
        inst[(row,col)]=(t,d)
        if t!=0x5C: continue
        raw5c+=1
        raw400+= 1 if len(d)>=0x54 and struct.unpack_from('<H',d,0x52)[0]&0x400 else 0
    for (row,col),(t,d) in sorted(inst.items()):
        if t==0x5C and len(d)>=0x54 and struct.unpack_from('<H',d,0x52)[0]&0x400:
            inst400.append((os.path.relpath(f,root),row,hex(col)))
print(raw5c,raw400,len(inst400),inst400)
```

Measured output:
`590 28 6 [('CW/M1A1.MIS', 1, '0x6b'), ('CW/M3B.MIS', 1, '0x6b'), ('CW/M4A1.MIS', 1, '0x43'), ('CW/M4A1.MIS', 1, '0x6b'), ('CW/UN.MIS', 1, '0x43'), ('CW/UN.MIS', 1, '0x6b')]`

Breakdown: 15 mission archives (`CW/FE.MIS` has 0 spawn records; 14 archives contain spawn records,
and all 14 contain flagged raw records), **590 kind-0x5C chunk records, 28 of them with
`+0x52 & 0x400`** (row 0: 182 records, 0 flagged; row 1: 408 records, 28 flagged). All 28 are row 1,
columns `0x6B` (`+0x2E = 50`, `+0x4C = 2048`, `+0x3A = 0`, `+0x52 = 0x0400`) and `0x43` (`+0x2E = 0`,
`+0x4C = 1228`, `+0x3A = 0`, `+0x52 = 0x0400`). Under the per-archive `gInstallSpawnRecord`
last-record-wins rule (`gInstallSpawnRecord.c:57-68`), the installed bank keeps **6** flagged
records: `('CW/M1A1.MIS', 1, '0x6b')`, `('CW/M3B.MIS', 1, '0x6b')`, `('CW/M4A1.MIS', 1, '0x43')`,
`('CW/M4A1.MIS', 1, '0x6b')`, `('CW/UN.MIS', 1, '0x43')`, `('CW/UN.MIS', 1, '0x6b')`. Installed
player weapon cell-event columns `0xAA` and `0xAF` both carry `+0x52 = 0x01C2`, and `CW/M3A.MIS`
row-1 `0x64` is kind `0x5B` with child `0x43`.

### Code-side confirmation (base `57aec567`)

- `src/FutureCop.View/LevelSceneEnemyVisuals.cs:257-275` (`DrawGroundMarker`): returns early at
  `:269` (`if ((effect.Flags & 0x400) != 0) return;`), and only calls
  `RadialContactDamage.ApplyBandedRadialDamage` (`:272-274`). No other `0x400` branch exists in
  `LevelSceneEnemyVisuals.cs`.
- `RadialContactDamage.ApplyConeContactDamage` (`src/FutureCop.Game/RadialContactDamage.cs:212`,
  `:223`) has 0 callers in `src/` (only test references in
  `tests/FutureCop.Assets.Tests/RadialContactDamageTests.cs:132`, `:390` and
  `tests/host/radial-blast/`).
- `DomeMuzzleEffect` (`src/FutureCop.View/BeamGeometry.cs:748-779`, full class `:737-931`) and
  `LevelSceneEnemyVisuals.cs` (`AddCellEventNode` `:228-233`, `AdvanceEnemyMuzzleEffects` `:213-214`)
  do not keep placement row `base+0x18`. `OnCellEventNode`
  (`src/FutureCop.View/LevelWeapons.cs:894`) only receives player weapon `SpawnCellEvent` columns
  (`0xAA` and `0xAF`, both `+0x52 = 0x01C2`); no port path spawns row 1 with column `0x6B` or `0x43`.
- `EnemySpawnTable.ScanBankRecords` (`src/FutureCop.Game/EnemySpawnTable.cs:72-93`) matches the
  `tACT` scan used by the census above.

### Covering tests (base `57aec567`)

The todo text does not name test classes directly. Filtered runs in `tests/FutureCop.Assets.Tests`
covering the ground-marker, cell-event, dome-muzzle, and radial-contact-damage paths at base
`57aec567` (with `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`,
`FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`):

- `CellEventConsumptionTests`: exit `0` — Failed `0`, Passed `9`, Skipped `0` (Total `9`)
- `RadialContactDamageTests`: exit `0` — Failed `0`, Passed `11`, Skipped `0` (Total `11`)
- `RadialContactDamageGoldenTests`: exit `0` — Failed `0`, Passed `58`, Skipped `0` (Total `58`)
- `MuzzleEffectGeometryTests`: exit `0` — Failed `0`, Passed `8`, Skipped `0` (Total `8`)
- `DomePatchShadedDrawTests`: exit `0` — Failed `0`, Passed `1`, Skipped `0` (Total `1`)

### Reachability: negative, per row-1 spawn site (historical base `57aec567`)

**Historical claim only; the alleged exhaustive site list and the conclusions in this section are
superseded by the `4a190bb1` investigation and Open above/below.**

The flagged records live only in bank 1, so a producer must spawn **row 1** with column `0x6B` or
`0x43`. Every `gSpawnTypeAtOwner` call site with a row-1 argument, and its measured column source:

| C site | column source | shipped values |
| --- | --- | --- |
| `gWeaponFireDispatch.c:289`, `:295` (also `gWriteCellEventValue.c:58` via `def+0x1B`) | fired half `+0x1B` | `0x64`, `0x69` (action `0x11`), `0xAA`, `0xAF` (action `0x0F`) — 14 archives |
| `gAttachPartEffect.c:246`, `gAttachNearPlayerEffect.c:247` | effect record `+0x0F` | `0x00` on every player-owned row-1 record |
| `gBeamPartUpdate.c:429`, `:437` | ribbon record `+0x1A` / `id` | `0x00` on every player-owned row-1 record |
| `gHandlePlayerHitMessage.c:80` | fixed | `0xCD` |
| `gStepBurstProjectileMotion.c:174` | `unkB5 = data->unk4A` (`gInitLinkedProjectile.c:125`) | no shipped record has `+0x4A` in `{0x43, 0x6B}` |
| `gGuidedProjectileUpdate.c:424` | `mi.unk4B`, always `-1` (`gSpawnSceneNode.c:245`) | `0xFF` |
| `gUpdatePlayerEntity.c:263`, `gRetirePlayerUnit.c:98`, `:99`, `gUpdateResupplyEntity.c:178` | fixed | `4`, `3`, `9`, `0xC8` |

The spawn record's child column (`+0x15`) does point at `0x43`: M3A.MIS row-1 `0x64` (kind `0x5B`,
child `0x43`). It cannot spawn it: the only reader is `gFireRayAttack.c:214` (`t2`), and both of its
`gSpawnTypeAtOwner` calls pass row 0 (`:446`, `:460`).

Enemy, placed-prop and scripted owners cannot reach bank 1 at all:
`gGetEntitySpawnBank` (`gGetEntitySpawnBank.c:42-70`) returns `1` only for kind `1` or `0x12`
(`:49-51`) or for kinds `7`/`2`/`0xF` linked via `+0xC0`/`+0xC8` to kind `0x12` (`:52-64`), and
`0` otherwise (`:65-69`). Thus `gSpawnEntityPrimaryType.c:57`, `gTraceWeaponSphereRays.c:122`,
`gRefreshEntitySlotSpawns.c:73`, `:83`, and `gSpawnEntitySlotTypes.c:80-101` all spawn enemy/prop
effects into row 0, and the scripted `gDispatchSpawnCommand.c:38` (`case 0x64`) passes row `0` too
(`gSpawnTypeAtOwner(object, kind, 0, 0, 0)`). Row 0 carries 0 of its 182 kind-0x5C records with
`0x400`.

The player-reachable kind-0x5C row-1 records are exactly columns `0xAA` and `0xAF`, both
`+0x52 = 0x01C2` — the `0x400` bit is clear. So the port's early return in `DrawGroundMarker`
(`Flags & 0x400` at `LevelSceneEnemyVisuals.cs:269`) stays and the placement row `base+0x18` is not
needed.

## Open

- Prove or disprove the three candidate player-beam paths on retail's actual loader and runtime:
  weapon id `0x12`, attachment success, row-1 kind `0x57` callback, raycast/collision,
  spawn flag gate, flagged `0x6B` node, and actual cone contact. Audit the other descriptor
  producers and runtime aliases rather than inferring global reachability from this data match.
- Complete the debris owner `+0x64` and `+0x10` byte-range/alias/store audit, including cell-flag
  writers and real spawned owners; obtain the authorized independent disproof required before
  any negative or exclusive verdict. No port debris-field path exists.
- Finish the row-1 producer recheck, including the projectile runtime-template writers and the
  historical attachment-field and ownership claims. Verify loader stream boundaries, runtime
  installations and re-pin any remaining drifted citations.
- If a shipped producer reaches the branch, deliver placement axis and cone damage through the
  production path with a non-vacuous original/port regression; this investigation changes no
  production code. The port still omits the branch.
- Run the lead-owned full Retail suite at the integrated delivery SHA and asset-free CI. Kai
  playtest / audible-visual verification remains unperformed; determine applicability after
  reachability is established. No visual or audible result is inferred from filtered tests.
