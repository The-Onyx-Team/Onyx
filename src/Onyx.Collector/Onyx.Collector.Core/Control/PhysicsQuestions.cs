using System.Globalization;
using Onyx.Collector.Core.Crypto;

namespace Onyx.Collector.Core.Control;

/// <summary>
/// Easy physics questions by topic, answered with a word or a whole number. Kept short, because the question is shown
/// in large type above the keyboard. Answers accept the usual synonyms, symbols and the German word.
/// </summary>
public static class PhysicsQuestions
{
    /// <summary>A question from a random topic, so topics with more questions don't come up more often.</summary>
    public static ControlQuestion Next(Random random)
    {
        var questions = Topics[random.Next(Topics.Count)].Questions;
        return questions[random.Next(questions.Count)];
    }

    public static readonly IReadOnlyList<(string Topic, IReadOnlyList<ControlQuestion> Questions)> Topics =
    [
        ("Motion and forces",
        [
            new("Which force pulls a dropped ball to the ground?", Gravity),
            new("Which force slows down a box sliding across the floor?", "friction|frictional force|friction force|Reibung|Reibungskraft"),
            new("What is the SI unit of force?", "newton|newtons|N"),
            new("Force equals mass times what?", "acceleration|a|Beschleunigung"),
            new("Whose three laws describe how things move?", "Newton|Isaac Newton|Sir Isaac Newton|Newton's"),
            new("You cycle 30 km in 2 hours. What is your average speed in km/h?", Number(15, "km/h")),
            new("A car drives at 60 km/h for 3 hours. How many km does it cover?", Number(180, "km")),
            new("What force in newtons accelerates 2 kg at 3 m/s²?", Number(6, "N", "newton", "newtons"))
        ]),
        ("Energy",
        [
            new("What is the SI unit of energy?", "joule|joules|J"),
            new("What is the SI unit of power?", "watt|watts|W"),
            new("What is the energy of a moving object called?", "kinetic energy|kinetic|kinetische Energie|Bewegungsenergie"),
            new("You push with 10 N over 2 m. How much work is that in joules?", Number(20, "J", "joule", "joules")),
            new("A 100 W lamp is on for 10 hours. How many kWh does it use?", Number(1, "kWh") + "|one"),
            new("A motor does 100 J of work in 5 s. What is its power in watts?", Number(20, "W", "watt", "watts"))
        ]),
        ("Heat",
        [
            new("At how many °C does water boil at sea level?", Number(100, "°C", "degrees", "degrees Celsius")),
            new("At how many °C does water freeze?", Number(0, "°C", "degrees", "degrees Celsius") + "|zero"),
            new("What is it called when a solid turns into a liquid?", "melting|melt|it melts|fusion|Schmelzen"),
            new("What is it called when a gas turns into a liquid?", "condensation|condensing|condense|liquefaction|Kondensation|Kondensieren"),
            new("Which temperature unit starts at absolute zero?", "kelvin|K|degrees Kelvin|Rankine"),
            new("Does ice float or sink in water?", "float|floats|it floats|schwimmt"),
            new("Do most metals expand or shrink when heated?", "expand|they expand|expands|ausdehnen")
        ]),
        ("Sound and waves",
        [
            new("What is the unit of frequency?", "hertz|Hz"),
            new("Which is faster in air: light or sound?", "light|Licht"),
            new("Can sound travel through empty space: yes or no?", "no|nein"),
            new("What do you call a sound that bounces back from a wall?", "echo|an echo|the echo"),
            new("Which unit is used for how loud a sound is?", "decibel|decibels|dB|Dezibel|phon|sone"),
            new("A string swings 50 times in 10 s. What is its frequency in Hz?", Number(5, "Hz", "hertz") + "|five"),
            new("Does a higher frequency make a tone higher or lower?", "higher|high|höher")
        ]),
        ("Light",
        [
            new("Which glass object splits white light into colours?", "prism|a prism|glass prism|Prisma"),
            new("Which colour do red and green light make together?", "yellow|gelb"),
            new("What is the bending of light as it enters water called?", "refraction|light refraction|Brechung|Lichtbrechung"),
            new("Which colour of the rainbow has the longest wavelength?", "red|rot"),
            new("Light hits a mirror at 30°. At how many degrees does it leave?", Number(30, "°", "degrees")),
            new("Is a magnifying glass a convex or a concave lens?", "convex|konvex"),
            new("About how many km does light travel in one second?", Number(300000, "km", "km/s") + "|300,000|300,000 km|300,000 km/s|299792|299,792")
        ]),
        ("Electricity",
        [
            new("What is the unit of voltage?", "volt|volts|V"),
            new("What is the unit of electric current?", "ampere|amperes|amp|amps|A"),
            new("What is the unit of electrical resistance?", "ohm|ohms|Ω"),
            new("12 V across 4 Ω: how many amperes flow?", Number(3, "A", "amp", "amps", "ampere", "amperes") + "|three"),
            new("A device draws 2 A at 10 V. What is its power in watts?", Number(20, "W", "watt", "watts")),
            new("Which particles carry the current in a copper wire?", Electron),
            new("Which conducts electricity better: copper or rubber?", "copper|Kupfer")
        ]),
        ("Magnetism",
        [
            new("How many poles does a bar magnet have?", Number(2, "poles") + "|two"),
            new("Do two north poles attract or repel each other?", "repel|they repel|repel each other|they repel each other|abstoßen"),
            new("Which instrument points north using Earth's magnetic field?", "compass|a compass|magnetic compass|Kompass"),
            new("Which does a magnet attract: iron or aluminium?", "iron|Eisen"),
            new("What is a magnet made of a coil and a current called?", "electromagnet|an electromagnet|electro magnet|solenoid|Elektromagnet")
        ]),
        ("Atoms",
        [
            new("Which particle in an atom has a negative charge?", Electron),
            new("Which particle in the atomic nucleus has no charge?", "neutron|neutrons|the neutron|Neutronen"),
            new("What is the centre of an atom called?", "nucleus|the nucleus|atomic nucleus|core|Kern|Atomkern"),
            new("How many protons does a hydrogen atom have?", Number(1, "proton") + "|one"),
            new("What is splitting a heavy atomic nucleus called?", "fission|nuclear fission|Kernspaltung|Spaltung"),
            new("What powers the Sun: nuclear fusion or fission?", "fusion|nuclear fusion|Kernfusion")
        ]),
        ("Pressure and fluids",
        [
            new("What is the SI unit of pressure?", "pascal|pascals|Pa"),
            new("Which instrument measures air pressure?", "barometer|a barometer"),
            new("Does the pressure rise or fall as you dive deeper?", "rise|rises|it rises|increases|steigt"),
            new("What is the upward push of water on a ship called?", "buoyancy|buoyant force|buoyancy force|upthrust|Auftrieb|Auftriebskraft"),
            new("100 N press on 2 m². What is the pressure in pascals?", Number(50, "Pa", "pascal", "pascals")),
            new("10 g of a material fill 2 cm³. What is its density in g/cm³?", Number(5, "g/cm³") + "|five")
        ]),
        ("Space",
        [
            new("Which planet is closest to the Sun?", "Mercury|Merkur"),
            new("Which is the largest planet in the solar system?", "Jupiter"),
            new("How many planets does the solar system have?", Number(8, "planets") + "|eight"),
            new("Which force keeps the planets in orbit around the Sun?", Gravity),
            new("Is gravity on the Moon stronger or weaker than on Earth?", "weaker|it is weaker|schwächer"),
            new("About how many minutes does sunlight take to reach Earth?", Number(8, "min", "minutes") + "|eight"),
            new("Which star is closest to Earth?", "Sun|the Sun|our Sun|Sonne|die Sonne")
        ])
    ];

    private const string Gravity = "gravity|gravitation|gravitational force|force of gravity|the force of gravity|"
                                   + "gravity force|Schwerkraft|Gravitationskraft";

    private const string Electron = "electron|electrons|the electron|the electrons|Elektron|Elektronen";

    /// <summary>The number alone, or followed by one of its units, with or without a space.</summary>
    private static string Number(int value, params string[] units)
    {
        var number = value.ToString(CultureInfo.InvariantCulture);
        return string.Join('|', units.SelectMany(u => new[] { $"{number} {u}", number + u }).Prepend(number));
    }
}
