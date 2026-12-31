using System.Collections.Generic;
using System.Linq;
using CSGSI.Nodes;

namespace FragFlash
{
    /// <summary>Names of the optional subfolders inside the picture folder.</summary>
    public static class OverlayFolders
    {
        public const string Main = "";
        public const string Rare = "rare";

        public static readonly string[] Special =
        {
            "headshot", "knife", "2k", "3k", "4k", "ace", Rare, "death", "mvp", "win", "loss", "assist"
        };

        /// <summary>Folder name, as CS2 calls the weapon, and the name shown to the user.</summary>
        public static readonly IReadOnlyDictionary<string, string> Weapons = new Dictionary<string, string>
        {
            ["ak47"] = "AK-47", ["aug"] = "AUG", ["awp"] = "AWP", ["cz75a"] = "CZ75-Auto", ["deagle"] = "Desert Eagle",
            ["elite"] = "Dual Berettas", ["famas"] = "FAMAS", ["fiveseven"] = "Five-SeveN", ["g3sg1"] = "G3SG1",
            ["galilar"] = "Galil AR", ["glock"] = "Glock-18", ["m249"] = "M249", ["m4a1_silencer"] = "M4A1-S",
            ["m4a1"] = "M4A4", ["mac10"] = "MAC-10", ["mag7"] = "MAG-7", ["mp5sd"] = "MP5-SD", ["mp7"] = "MP7",
            ["mp9"] = "MP9", ["negev"] = "Negev", ["nova"] = "Nova", ["hkp2000"] = "P2000", ["p250"] = "P250",
            ["p90"] = "P90", ["bizon"] = "PP-Bizon", ["revolver"] = "R8 Revolver", ["sawedoff"] = "Sawed-Off",
            ["scar20"] = "SCAR-20", ["sg556"] = "SG 553", ["ssg08"] = "SSG 08", ["tec9"] = "Tec-9",
            ["ump45"] = "UMP-45", ["usp_silencer"] = "USP-S", ["xm1014"] = "XM1014", ["taser"] = "Zeus x27"
        };

        /// <summary>Everything that can have its own sounds: the weapons above, knives and grenades.</summary>
        public static readonly IReadOnlyDictionary<string, string> SoundWeapons = new Dictionary<string, string>(Weapons)
        {
            ["knife"] = "Knife", ["hegrenade"] = "HE Grenade", ["molotov"] = "Molotov", ["incgrenade"] = "Incendiary Grenade"
        };

        public static IEnumerable<string> All => Special.Concat(Weapons.Keys).Prepend(Main);

        public static string FromWeapon(WeaponNode weapon)
        {
            const string prefix = "weapon_";
            string name = weapon.Name ?? "";
            if (name.StartsWith(prefix)) name = name.Substring(prefix.Length);
            return Weapons.ContainsKey(name) ? name : "";
        }

        public static string SoundWeapon(WeaponNode weapon)
        {
            if (weapon.Type == WeaponType.Knife) return "knife";
            const string prefix = "weapon_";
            string name = weapon.Name ?? "";
            if (name.StartsWith(prefix)) name = name.Substring(prefix.Length);
            return SoundWeapons.ContainsKey(name) ? name : "";
        }

        public static string FromMoment(Moment moment) => moment switch
        {
            Moment.Death => "death",
            Moment.Mvp => "mvp",
            Moment.RoundWin => "win",
            Moment.RoundLoss => "loss",
            _ => "assist"
        };
    }
}
