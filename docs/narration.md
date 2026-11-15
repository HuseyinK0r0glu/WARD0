# WARD 0 — Progress Presentation I — Narration

Deck: `FirstProgressPresentation.pptx` (21 slides). Total time: 10 minutes.

| Order | Speaker | Slides | Time |
|---|---|---|---|
| 1 | Hüseyin | 1–5 (with the 60-second video) | 0:00 – 2:45 |
| 2 | Can | 6–9 | 2:45 – 5:00 |
| 3 | Görkem | 10–14 | 5:00 – 7:15 |
| 4 | Fikret | 15–21 | 7:15 – 10:00 |

The text fills the 10 minutes with almost no spare time, so practise with a timer. Speak slowly and look at the audience, not at the screen. The times next to each slide are a guide. If you are late, skip the sentences marked *(optional)*.

---

## 1. Hüseyin — slides 1 to 5

### Slide 1 — WARD 0 (about 15 seconds)

Hello everyone. We are Null Sector Studios. My name is Hüseyin, and my teammates are Can, Görkem and Fikret.

Today we will show you how far WARD 0 has come since our proposal. Every picture and every video in these slides comes from the game as it runs today.

### Slide 2 — What is WARD 0? (about 30 seconds)

First, a short reminder. WARD 0 is a first-person horror game.

A gas leak in a deep mine makes the miners sick and dangerous. You are the technician at the quarantine checkpoint above the mine. The miners come to you one by one. You scan each miner, and then you clear the healthy ones and incinerate the infected ones.

When the facility breaks down, you must go down into the mine, repair it, and find your way back.

### Slide 3 — Since the proposal (about 35 seconds)

This table compares our plan with the game today.

The first three lines are done. We have the booth, the mine, and the interaction with every switch, lever and door.

The scanners are only partly done. We have the X-ray and the bioscan, but the other scanners and the blood draw are still missing.

The last four lines were planned for later, but we finished them early, because we could not test the game without them.

### Slide 4 — A full shift is playable (about 15 seconds)

You can now play one full shift from start to finish. It has four steps: triage, breakdown, the mine, and the return.

Instead of explaining them, let us show you. This is one minute of the game.

### Slide 5 — Gameplay video (60 seconds)

**Click once to start the video. It has no sound, so speak over it. Say each line when you see that moment on the screen.**

*(0:00, the desk)* This is the desk. The player turns on the power, the X-ray and the bioscan.

*(0:05, the screens)* Now the analysis runs. The scans show a problem, so this miner is infected.

*(0:12, the cell)* The player pulls the lever, and the miner is burned.

*(0:19, red light)* Then the alarm starts. The facility is breaking down, and we take the elevator.

*(0:33, the tunnel)* Now we are in the mine. We walk to the first broken machine with our torch.

*(0:42, the steam)* We repair it, and steam fills the screen.

*(0:48, the rocks)* When the steam is gone, the tunnel behind us has collapsed.

*(0:52, the patrol)* And we are not alone down here. An infected miner is walking towards us.

*(when the video ends)* Now Can will show you these parts one by one.

---

## 2. Can — slides 6 to 9

### Slide 6 — Quarantine checkpoint (about 30 seconds)

Thank you, Hüseyin. This is the first scene of the game, the quarantine checkpoint.

On the left you see the booth with the technician. On the right you see the blast door of the airlock, and the cell where the miners wait behind the glass.

We did not place these objects by hand. Our own code builds the whole level. If we change the code and press one button, the level is built again.

### Slide 7 — Diegetic desk and scanners (about 40 seconds)

This is the desk where the player works. Everything the player needs is on this desk. There is a power switch, an X-ray screen, a bioscan screen, an analysis button, and three gauges.

On the left is a healthy miner. The scans are clean and the needles are normal. On the right is an infected miner. Both screens show a problem, and the needles are in the red.

*(optional)* To be honest, the screens show pictures that we prepared. Later they will show a live view from a second camera.

### Slide 8 — Miners (about 25 seconds)

These are our miners. We did not download these models. Our code builds them, with their bodies, their clothes and their textures.

Each miner can look different. When a miner is infected, the game changes the skin and the eyes, as you see on the right.

### Slide 9 — Verdicts have consequences (about 35 seconds)

Every decision has a price, and both mistakes from our proposal are in the game.

On the left, the player burned a healthy miner. The game tells you that your sanity is now lower, and it will never come back.

On the right, the player cleared an infected miner. The miner attacks the glass and breaks out, and the shift is over.

Now Görkem will take you down into the mine.

---

## 3. Görkem — slides 10 to 14

### Slide 10 — The mine (about 30 seconds)

Thank you, Can. This is the second scene, the mine.

The mine has six rooms and eighteen tunnel pieces. Each room has its own signs, like chalk marks, torches and minecarts. There is no map in the game, so the player must remember these signs to find the way back.

Some lamps are broken, so the player needs the torch, and the torch has a battery.

### Slide 11 — Repairs, steam and collapsing tunnels (about 30 seconds)

You saw this in the video. The player must repair three machines, and every repair is loud.

When the repair is finished, steam fills the screen. While the player cannot see, the tunnel behind them collapses, and they must find a new way.

The game always checks that one way to the elevator stays open, so the player is never trapped.

### Slide 12 — Patrols (about 25 seconds)

Infected miners walk between the rooms. They do not use a navigation system. They follow fixed paths that we designed, so they always behave the same way and they never get stuck.

They can see you and they can hear you. If you run, they hear you from far away. If you crouch behind a minecart, you can hide.

### Slide 13 — Dual sanity (about 30 seconds)

Sanity has two parts. The first part is permanent. It drops when you burn an innocent miner, and it never comes back. The second part is temporary. It drops when you stand in the gas, and it comes back when you go upstairs.

These three pictures show the same place. When sanity gets lower, the screen gets darker and harder to see.

### Slide 14 — 3D models and the art pipeline (about 20 seconds)

All of our 3D models are made by code. Here you see a tunnel piece, the blast door, and the hand tools.

Because everything comes from code, the game has one look, and we do not have any licence problems.

Now Fikret will finish our presentation.

---

## 4. Fikret — slides 15 to 21

### Slide 15 — Interface and 2D (about 20 seconds)

Thank you, Görkem. The game has very little text on the screen. It only shows your goal and one short hint.

At the top you see the result screens. Each one tells you what happened and what to do next time. At the bottom right are the scanner pictures, which are our 2D work so far.

### Slide 16 — Audio (about 15 seconds)

The footsteps are real recordings for metal, gravel and water. The other sounds, like the alarm and the steam, are made by code. Sound is also part of the game, because the patrols can hear your steps.

### Slide 17 — Code and performance (about 20 seconds)

We have 44 game scripts and 16 builder scripts. That is about 8,900 lines of C#.

We also had a real performance problem, because the game was slow at the start. We measured it and we fixed it.

### Slide 18 — The verdict, in code (about 25 seconds)

Here is a real piece of our code. This function runs when the player gives a decision.

If you clear an infected miner, the miner attacks and the shift fails. If you burn a healthy miner, the sanity system takes a permanent loss. After that, the next miner comes, or the breakdown starts.

The rule is short, because each object controls its own behaviour.

### Slide 19 — What is not done (about 25 seconds)

We also want to be honest about what is missing.

We planned four scanners, but we have two. The blood draw is not in the game yet. The infection follows a fixed order, so we still need the symptom system. And we have no unit tests yet.

None of these things stop the game loop, and that is why we planned them for later.

### Slide 20 — Plan to final (about 30 seconds)

Our milestones stay the same as in the proposal, and every task has an owner.

Right now, Can finishes the real X-ray camera, and Hüseyin writes the unit tests. In weeks six to nine, I make the thermal and UV scanners, Can adds the blood draw, Hüseyin builds the symptom system, and Görkem makes the tunnel swap. After that we add more shifts and a menu, and week twelve is for testing, the trailer and the Steam build.

### Slide 21 — Live demo and questions (about 10 seconds)

That is our progress. We are happy to show you the game live and to answer your questions. Thank you for listening.

---

## Before you present

- Practise once together with a timer. The spoken text is about 1,250 words, plus the 60-second video.
- Open the PowerPoint file before the presentation and play slide 5 once, to check that the video starts on click on that computer. If it does not, open `docs/gameplay_60s.mp4` directly.
- The video has no sound. Hüseyin speaks over it. Practise the timing two or three times.
- The owner names on slide 20 follow the roles in the proposal. If your real split is different, change the slide and Fikret's text together.
- When you finish your part, say the next speaker's name clearly, as written above.
- If someone asks who built what, answer truthfully.
