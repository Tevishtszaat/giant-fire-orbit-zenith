# Hullwalker 1.5.7 in-game test list

Ship gravity is off by default. Tests 1–12 are the normal lock and edge guard; 13–20 need `ShipGravity = true` under `[Experimental]` in `BepInEx\config\dev.hullwalker.cfg`. If the bar says `HULLWALKER off (F9)`, press F9 once; the choice is saved.

Single player (or co-op host) first:
1. **Lock:** stand on a parked CV. The bar should turn teal and read `HULLWALKER boots <ship>` within a moment (the ship's name, not `Physics`, `GameObject` or `blocksCollider`).
2. **Ride:** have a pilot (a friend, or autopilot) fly the CV slowly, then fast with turns. You should stay put on the deck. Jumping in place should keep you on the ship.
3. **Glass, truss, wings:** walk onto glass decks, truss walkways and out onto a wing while the pilot flies. The bar must stay teal.
4. **Edge guard (default on):** walk toward an open edge or the bottom of the ramp of a moving CV, and try jumping off the side. You should be held at the edge, and the bar turns red with `Mag boots engaged — press F9 to disengage and leave the hull`. Inside the ship (stairs, gaps, lifts, dropping to a lower deck) it must never appear.
5. **Rounded and sloped edges:** walk onto rounded, sloped and wedge blocks at the edge of the hull. You should be held on the hull, not slide off.
6. **Jetpack over the deck:** jetpack up from an open deck. You should stop about 4 m up with the same alert, still locked.
7. **F9 then leave:** press F9 at the edge, then walk or jump off. The bar should read `HULLWALKER off (F9)` and the ship should fly away from you, not drag you. Press F9 again on board to lock again.
8. **F9 persistence:** press F9 (off), quit, relaunch. It should still be off. Press F9 again to turn on.
9. **Seat / cockpit:** sit in a seat while the pilot flies. Nothing should change; getting up should re-lock after a moment.
10. **Warp:** sit down, let the pilot warp, stand up in the new sector. You should be on the deck and re-lock after a moment.
11. **Standing still:** stand still on the deck for 10 s, in first person and in third person (`V`). No hopping; the `Vertical (2.0 s)` log line should show a range of a few cm at most.
11b. **Zoom:** in third person, zoom the camera all the way out with the mouse wheel and back in, standing and walking. You stay locked; the log shows no `Motion reference: ... -> ... (camera, no body found)`.
12. **No ship control:** confirm none of your keys steer or speed up the ship. Only the pilot does.

Ship gravity (`ShipGravity = true`):
13. **Roll:** stand on an SV or CV while the pilot rolls it slowly to 90° and then upside down. You should stay on the deck and turn with it. The log should show `Ship gravity on:` and `Own colliders: N under Players/Player_<id>`.
14. **Upside down and sideways:** walk around on the inverted ship and on a sideways hull face, then stand still. No spinning, no hopping, no sliding (`Hullwalker lifted you 0x` in the 2 s log line).
15. **Ceiling indoors:** locked inside a room, jetpack up to the ceiling. Your boots move onto it (`Boots moved to ...`). Walk around, then F9 to let go.
15b. **F9 next to a wall:** standing on the deck right next to a wall or rounded block, press F9 twice (off, on). You lock onto the deck (`a floor ... turned 0 deg`), never onto the wall.
16. **Underside, F9:** float under a parked ship within 2 m and press F9, in first person and in third person. You should turn about your centre and stand on the underside (`turned 180 deg about your centre`). Never `Head [SphereCollider ...]`.
17. **Underside, jetpack:** with the lock free, jetpack up until your head touches the underside. After a quarter of a second you flip onto it.
18. **Low ceiling:** walk and jump under a low ceiling. You must not flip.
19. **Edge guard upside down:** walk toward the edge of the underside. You are held at the edge until F9.
20. **Let go:** press F9 while upside down. The game's gravity comes back (`Ship gravity off`).

Co-op (both players EAC off, both with the plugin, you hosting):
21. Stand within 1–2 m of your friend on a moving deck, both in first person. Neither of you should be lifted or shifted.
22. One pilots, the other walks; then swap. Ride slow then fast.
23. Your friend (joining player) repeats 3, 4, 7 and, with ship gravity on, 13.

Afterwards send both players' `BepInEx\LogOutput.log`. Useful lines: `Local body:`, `Boots locked to`, `Detached:`, `Deck probe:`, `Edge guard:`, `Game is (not) carrying the view`, `Ship gravity`, `Own colliders:`, `Grab:`, `Grab refused`, `grab lost:`, `Vertical (2.0 s):`.
