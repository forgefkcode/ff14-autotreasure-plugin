# Third-party notices

## BossMod.Maps.dll

The BossMod.Maps module pack (released under the `bossmod-maps` tag) is built against Boss Mod (awgil/ffxiv_bossmod, TC port lilasrepo/ffxiv_bossmod) and contains modules ported from BossmodReborn (FFXIV-CombatReborn/BossmodReborn), both under this license:

```
BSD 3-Clause License

Copyright (c) 2022-2024, Andrew Gilewsky

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its
   contributors may be used to endorse or promote products derived from
   this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

The Gambler's Lure card decoding follows McVaxius/ADS (HigherLowerCardVfxSolverService) and the cash-out table follows McVaxius/LootGoblin (TreasureHighLowSolver); both were reimplemented, no code was copied.

## BossMod-BLU-G12

The blue mage package (released under the `bossmod-blu-g12` tag) holds a modified build of Boss Mod (awgil/ffxiv_bossmod, TC port cycleapple/ffxiv_bossmod 0.1.4.3) with a blue mage rotation for G12 added. Boss Mod is under the same BSD 3-Clause License as above (Copyright (c) 2022-2024, Andrew Gilewsky); a copy is in the package.

## Other plugins in repo.json

vnavmesh, Lifestream, RotationSolver Reborn, Wrath Combo, Boss Mod Reborn, XivTreasureParty and Boss Mod are not hosted here: their repo.json entries are copied from the TC repositories cycleapple/DalamudPlugins-TW-API13-Extended and lilasrepo/DalamudPlugins (tools/sync_repo.py), and the downloads come from there. They belong to their authors and porters.
