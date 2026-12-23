/* ===========================================================================
   Build-time configuration for Code Astrogator.
   Edit this file BEFORE building the VSIX, then rebuild + reinstall — the values
   are baked into the shipped WebUI (there is no runtime/settings override).

   Used by app.js to point the announcement + update banners at a GitHub repo:
     - announcement: https://raw.githubusercontent.com/<githubRepo>/<noticeBranch>/notice.json
     - update check: https://api.github.com/repos/<githubRepo>/releases/latest
   =========================================================================== */
window.CPFC_CONFIG = {
  // GitHub "owner/repo" the banners read from. Change this to point at your fork.
  githubRepo: "finex7070/CodeAstrogator",

  // Branch the raw announcement file (notice.json) is fetched from.
  noticeBranch: "master",

  // What the astronaut says in his speech bubble (stage.js), picked at random. Add/edit freely (plain text).
  // While a turn runs; swaps as new content streams in:
  workingPhrases: [
    "Plotting a course through the codebase…",
    "Engaging the hyperdrive…",
    "Dodging asteroid-field bugs…",
    "Consulting the star charts…",
    "Refueling the thrusters…",
    "Boosting past the stack-trace nebula…",
    "Negotiating with the compiler aliens…",
    "Navigating the semicolon belt…",
    "Charging the photon linter…",
    "Triangulating the bug's coordinates…",
    "Aligning the warp coils…",
    "Decoding transmissions from main()…",
    "Scanning distant repositories…",
    "Houston, we're shipping a feature…",
    "Warp speed engaged, captain…",
    "Threading through the merge-conflict belt…",
    "Polishing the cosmic edge cases…",
    "Recalibrating the flux capacitor…",
    "Venting the technical debt out the airlock…",
    "Spinning up the quantum debugger…",
    "Calibrating the deflector array against null pointers…",
    "Plotting a hyperjump past the legacy code…",
    "Scanning for life in the comment sections…",
    "Rerouting power to the refactor drive…",
    "Outrunning the deadline meteor shower…",
    "Syncing with the mothership repo…",
    "Compiling stardust into shippable code…",
    "Tractor-beaming the missing dependency aboard…",
  ],
  // Nothing runs, waiting for the next prompt:
  idlePhrases: [
    "Where to next, captain?",
    "All systems ready.",
    "Rocket's fueled. Just say the word.",
    "Awaiting your orders, captain.",
    "Which star system shall we debug today?",
    "Nice view up here. What's the plan?",
    "I polished the thrusters while you were thinking.",
    "Ready when you are, captain.",
    "Got a new course for me?",
    "The compiler aliens are quiet today…",
    "My wrenches are getting cold.",
    "Another mission?",
  ],
  // An approval or a question is open:
  askingPhrases: [
    "Captain, I need a decision from you.",
    "Which way, captain?",
    "Your call, captain.",
    "Hmm, I'd rather ask first…",
    "Requesting instructions, captain.",
    "I can't decide this one alone.",
  ],
  // A turn is done / was stopped / failed:
  landedPhrases: ["Touchdown! Mission complete.", "We have landed, captain.", "Back on solid ground.", "Mission accomplished!", "Smooth landing, if I may say so."],
  stoppedPhrases: ["Mission aborted. Standing by.", "Engines stopped, captain.", "Okay, okay, I'm landing."],
  errorPhrases: ["We hit some turbulence, captain.", "That didn't go as planned…", "Houston, we have a problem."],

  // Seasonal events (seasons.js): mixed in among the lines above on those days. No dates or years in them.
  seasonPhrases: {
    winter: {
      idle: ["Ho ho ho, captain!", "All I want for Christmas is a green build.", "I decorated the launch pad. Like it?", "Hot cocoa first, or straight to the next mission?", "Do you think Santa uses version control?", "No snow in space, so I brought some."],
      work: ["Making a list, checking it twice…", "Wrapping up the code with a bow…", "Following the brightest star…", "Giving Santa's sleigh the right of way…", "Unwrapping the next function…"],
      done: ["Special delivery, captain!", "One present for you, freshly built."],
    },
    newyear: {
      idle: ["Happy New Year, captain!", "Stand back, I'm lighting the next one!", "New year's resolution: fewer bugs.", "Ooooh! Aaaah!", "Cheers, captain!"],
      work: ["Counting down: 3… 2… 1…", "Dodging fireworks…", "Setting a course for the new year…", "Resolving last year's conflicts…"],
      done: ["That went off with a bang!", "Cheers to that, captain!"],
    },
    easter: {
      idle: ["Happy Easter, captain!", "I found an egg behind the rocket!", "Did you see a bunny just now?", "Shall we hop to the next mission?", "I hid a few Easter eggs. Not in the code, I promise."],
      work: ["Hunting for Easter eggs in the code…", "Hopping from file to file…", "Following the bunny…", "Down the rabbit hole…"],
      done: ["Found it! Right in the nest.", "Hop, hop, landed!"],
    },
    valentine: {
      idle: ["Roses are red, violets are blue, my rocket is ready, and so are you.", "Love is in the airlock.", "This rose is for you, captain.", "I love clean code. And you, captain.", "Be my co-pilot?"],
      work: ["Writing a love letter to the compiler…", "Matching brackets, happily ever after…", "Falling for this codebase…", "Delivering hearts at warp speed…"],
      done: ["Made with love, captain.", "Another perfect match!"],
    },
    april: {
      idle: ["This side up. Right?", "Nothing unusual here, captain.", "Don't press the red button.", "I replaced all semicolons with Greek question marks. Just kidding!", "The duck is my new co-pilot.", "Do I look different today?"],
      work: ["Flying backwards to save time…", "Deleting production… just kidding!", "Asking the rubber duck…", "Rewriting everything in COBOL…", "Turning it off and on again…"],
      done: ["Landed. Upside down, but landed.", "All bugs fixed! No joke."],
    },
    birthday: {
      idle: ["It's my birthday, captain!", "Cake first, code later?", "I wished for zero warnings.", "Help yourself to some cake!", "All these balloons are for me?"],
      work: ["Working on my birthday, for you, captain…", "Blowing out the candles…", "Unwrapping presents at warp speed…", "Saving you a piece of cake…"],
      done: ["Best birthday present ever!", "Done! Now, cake."],
    },
    halloween: {
      idle: ["Trick or treat, captain?", "Did you hear that? Behind the rocket…", "I'm not scared. Legacy code is worse.", "The pumpkin is staring at me.", "Happy Halloween, captain!"],
      work: ["Hunting ghosts in the machine…", "Exorcising the haunted modules…", "Brewing something in the cauldron…", "Chasing zombie processes…", "Crossing the graveyard of deprecated code…"],
      done: ["We made it out alive, captain!", "The ghosts are gone. Mostly."],
    },
  },
};
