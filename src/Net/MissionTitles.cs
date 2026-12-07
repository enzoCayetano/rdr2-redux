// The in-game title of each story mission script, for the log and the F10 note. Matched by hand from each script's
// dialogue and objective labels (src/Net/ConversationData.cs) against the missions' stories; the full table, with how
// sure each match is and the scripts left out, is docs/mission-titles.md. Scripts not listed keep their script name.
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public static class MissionTitles
    {
        static readonly Dictionary<string, string> Titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Chapter 1: Colter
            { "winter1", "Outlaws from the West" },
            { "winter2", "Enter, Pursued by a Memory" },
            { "rcm_pearson1", "The Aftermath of Genesis" },
            { "odriscolls1", "Old Friends" },
            { "winter4", "Who the Hell is Leviticus Cornwall?" },
            // Chapter 2: Horseshoe Overlook
            { "mudtown1", "Eastward Bound" },
            { "mudtown2", "Americans at Rest" },
            { "mudtown3", "Polite Society, Valentine Style" },
            { "reverend1", "Who is Not Without Sin" },
            { "hunting1", "Exit Pursued by a Bruised Ego" },
            { "bounty1", "Good, Honest, Snake Oil" },
            { "sean1", "The First Shall Be Last" },
            { "mary1", "We Loved Once and True I" },
            { "rcm_strauss11", "Money Lending and Other Sins I" },
            { "rcm_strauss21", "Money Lending and Other Sins II" },
            { "rcm_mudtown3_1", "Pouring Forth Oil I" },
            { "rcm_mudtown3_2", "Pouring Forth Oil II" },
            { "rcm_mudtown3_3", "Pouring Forth Oil III" },
            { "mudtown3b", "Pouring Forth Oil IV" },
            { "rcm_abigail11", "A Fisher of Men" },
            { "saloon1", "A Quiet Time" },
            { "utopia1", "Blessed are the Meek?" },
            { "utopia2", "An American Pastoral Scene" },
            { "mudtown4", "The Sheep and the Goats" },
            { "cornwall1", "An Honest Mistake" },
            // Chapter 3: Clemens Point
            { "rcm_sadie11", "Further Questions of Female Suffrage" },
            { "feud1", "The New South" },
            { "rcm_beau_and_penelope10", "The Course of True Love I" },
            { "rcm_beau_and_penelope11", "The Course of True Love II" },
            { "rcm_beau_and_penelope12", "The Course of True Love III" },
            { "grays1", "American Distillation" },
            { "braithwaites1", "Advertising, The New American Art" },
            { "trelawny1", "Magicians for Sport" },
            { "braithwaites2", "The Fine Joys of Tobacco" },
            { "grays2", "Horse Flesh for Dinner" },
            { "grays3", "A Short Walk in a Pretty Town" },
            { "mudtown5", "Sodom? Back to Gomorrah" },
            { "odriscolls3", "Blessed are the Peacemakers" },
            { "rcm_down1", "Money Lending and Other Sins III" },
            { "rcm_down3", "Money Lending and Other Sins III" },
            { "braithwaites3", "Blood Feuds, Ancient and Modern" },
            { "rcm_dutch21", "The Battle of Shady Belle" },
            // Chapter 4: Saint Denis
            { "mob1", "The Joys of Civilization" },
            { "susan1", "No, No and Thrice, No" },
            { "mob2", "Angelo Bronte, A Man of Honor" },
            { "odriscolls4", "Horsemen, Apocalypses" },
            { "mob3", "Urban Pleasures" },
            { "mob4", "Country Pursuits" },
            { "mob5", "Revenge is a Dish Best Eaten" },
            { "industry1", "The Gilded Cage" },
            { "industry3", "A Fine Night of Debauchery" },
            { "mary3", "Fatherhood and Other Dreams" },
            { "rcm_native1", "American Fathers I" },
            { "rcm_native2", "American Fathers II" },
            { "rcm_calderon1", "Help a Brother Out" },
            { "rcm_calderon2", "Brothers and Sisters, One and All" },
            { "saint_denis1", "Banking, The Old American Art" },
            // Chapter 5: Guarma
            { "guama1", "Lost and Not Quite Found" },
            { "guama2", "Welcome to the New World" },
            { "fussar1", "A Kind and Benevolent Despot" },
            { "fussar2", "Savagery Unleashed" },
            { "smuggler2", "Hell Hath No Fury" },
            { "guama3", "Paradise Mercifully Departed" },
            // Chapter 6: Beaver Hollow
            { "rcm_gang02", "Dear Uncle Tacitus" },
            { "gang1", "Fleeting Joy" },
            { "rcm_doctors_opinion1", "A Fork in the Road" },
            { "gang2", "Icarus and Friends" },
            { "gang3", "Visiting Hours" },
            { "rcm_beau_and_penelope21", "The Course of True Love V" },
            { "train_robbery1", "Just a Social Call" },
            { "train_robbery2", "The Delights of Van Horn" },
            { "train_robbery3", "The Bridge to Nowhere" },
            { "native_son1", "A Rage Unleashed" },
            { "native_son2", "Favored Sons" },
            { "native_son3", "The King's Son" },
            { "native1", "Archeology for Beginners" },
            { "native2", "The Fine Art of Conversation" },
            { "rcm_monroe11", "Honor, Amongst Thieves" },
            { "rcm_edith_down21", "Do Not Seek Absolution I" },
            { "rcm_edith_down22", "Do Not Seek Absolution II" },
            { "odriscolls5", "Goodbye, Dear Friend" },
            { "native3", "My Last Boy" },
            { "train_robbery4", "Our Best Selves" },
            { "finale1", "Red Dead Redemption" },
            // Epilogue
            { "marston1", "The Wheel" },
            { "marston5_1", "Simple Pleasures" },
            { "marston5_2", "Farming, for Beginners" },
            { "marston5_3", "Fatherhood, For Beginners" },
            { "marston4", "Old Habits" },
            { "marston2", "Fatherhood, For Idiots" },
            { "laramie1", "Jim Milton Rides, Again?" },
            { "sadie2", "Gainful Employment" },
            { "rcm_beechers11", "The Landowning Classes" },
            { "rcm_beechers12", "Home of the Gentry?" },
            { "marston6", "Bare Knuckle Friendships" },
            { "sadie5", "An Honest Day's Labors" },
            { "marston7", "The Tool Box" },
            { "beechers2_2", "A New Jerusalem" },
            { "sadie3", "A Quick Favor for an Old Friend" },
            { "marston8", "Uncle's Bad Day" },
            { "rcm_jack2", "Trying Again" },
            { "rcm_abigail31", "A New Future Imagined" },
            { "finale2", "American Venom" },
            { "finale3", "Ending Credits" },
        };

        /// <summary>The mission's in-game title, or null when the script isn't one we know.</summary>
        public static string Title(string script) =>
            script != null && Titles.TryGetValue(script, out var t) ? t : null;

        /// <summary>"mudtown3 (Polite Society, Valentine Style)", or the bare script name when the title isn't known.</summary>
        public static string Label(string script) =>
            Title(script) is string t ? $"{script} ({t})" : script;
    }
}
