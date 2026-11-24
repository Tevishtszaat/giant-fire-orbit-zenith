# Hullwalker 1.5.1 in-game test list

Before you start: your current `BepInEx\config\dev.hullwalker.cfg` has `Enabled = false` (F9 was left off). Hullwalker respects that, so the bar will say `HULLWALKER off (F9)` on first launch. Press F9 once to turn it on; it stays on from then on.

Single player (or co-op host) first:
1. **Lock:** stand on a parked CV. The bar should turn teal and read `HULLWALKER boots <ship>` within a moment.
2. **Ride:** have a pilot (a friend, or autopilot) fly the CV slowly, then fast with turns. You should stay put on the deck. Jumping in place should keep you on the ship.
3. **Glass, truss, wings (1.5.1):** on Asc_Salvage, walk onto the glass upper deck, along any truss walkway and out onto a wing while the pilot flies. The bar must stay teal (`HULLWALKER boots Asc_Salvage`, the ship's name, not `blocksCollider`).
4. **Edge guard (1.5.1, default on):** walk toward an open edge or the bottom of the ramp of a moving CV, and try jumping off the side. You should be held at the edge, and the bar turns red with `Mag boots engaged — press F9 to disengage and leave the hull`. Inside the ship (stairs, gaps, lifts, dropping from an upper deck to the main deck) it must never appear.
5. **Jetpack over the deck:** jetpack up from an open deck. You should stop about 4 m up with the same alert, still locked.
6. **F9 then leave:** press F9 at the edge, then walk or jump off. The bar should read `HULLWALKER off (F9)` and the ship should fly away from you, not drag you. Press F9 again on board to lock again. (With `EdgeGuard = false` in the cfg, stepping off works like 1.5.0: `free (stepped off)` within about 1/8 s, no drag.)
7. **Re-board:** walk back onto the ship (stopped or slow). It should lock again after you stand still or walk for a moment.
8. **F9 persistence:** press F9 (off), quit, relaunch. It should still be off. Press F9 again to turn on.
9. **Seat / cockpit:** sit in a seat while the pilot flies. Nothing should change; getting up should re-lock after a moment.
10. **Warp:** sit down, let the pilot warp, stand up in the new sector. You should be on the deck and re-lock after a moment. (Standing through a warp will show `free (teleport ...)`; that is expected, so sit down.)
11. **Lift / hangar:** ride a lift shaft up a few decks, or jetpack under the hangar roof, while the pilot flies. You should stay locked (no `free (left the deck ...)`).
12. **No ship control:** while walking with the lock on, confirm none of your keys (WASD, Space, Q/E, Shift) steer or speed up the ship. Only the pilot does.

Co-op (both players EAC off, both with the plugin, you hosting):
13. Stand within 1–2 m of your friend on a moving deck, both in first person. Neither of you should be lifted or shifted.
14. One pilots, the other walks; then swap. Ride slow then fast.
15. Your friend (joining player) repeats 3, 4 and 6.

Afterwards send both players' `BepInEx\LogOutput.log`. Useful lines: `Local body:`, `Boots locked to`, `Detached:`, `Deck probe:`, `Edge guard:`, `Game is (not) carrying the view`.
