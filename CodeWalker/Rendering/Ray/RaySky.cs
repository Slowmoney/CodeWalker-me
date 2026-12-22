using System.Numerics;
using CodeWalker.Mathematics;
using System;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// Physical sky for the path tracer, in photometric units: sky radiance in cd/m² (linear sRGB whose luminance is the
    /// photometric value), sun and moon illuminance in lux. World space is Z up (CodeWalker).
    /// Clear sky: the Preetham (Perez) analytic model by turbidity (the "analogue of Hosek–Wilkie" of the spec: no coefficient
    /// tables); with the sun under the horizon the model is held at the horizon and fades by e per degree (twilight), down to a
    /// faint night glow. Clouds: CIE overcast sky mixed in by cloudiness, the sun dimmed by (1 − cloudiness)².
    /// RaySky.hlsli is the same model on the GPU (RaySkyMap bakes it); keep the two in step.
    /// </summary>
    public static class RaySky
    {
        public const float SunAngularRadius = 0.00465f;
        public const float DefaultTurbidity = 2.5f;
        /// <summary>Lux outside the atmosphere (scaled so the zenith sun is ~100 000 lx through turbidity 2.5).</summary>
        public const float SunExtraterrestrialLux = 128000f;
        /// <summary>Moon illuminance = sun × this × the lunar phase function (full moon at the zenith ≈ 0.25 lx).</summary>
        public const float MoonRatio = 2.5e-6f;
        /// <summary>Night sky glow (airglow, scattered starlight), cd/m².</summary>
        public static readonly Vector3 NightGlow = new Vector3(0.00045f, 0.0005f, 0.00065f);
        public const float GroundAlbedo = 0.3f;

        public static float Cloudiness(string weather)
        {
            switch ((weather ?? "").Trim().ToUpperInvariant())
            {
                case "EXTRASUNNY": return 0;
                case "CLEAR": return 0.1f;
                case "CLOUDS": return 0.5f;
                case "SMOG": return 0.4f;
                case "FOGGY": return 0.8f;
                case "OVERCAST": return 0.9f;
                case "RAIN":
                case "THUNDER":
                case "CLEARING":
                case "SNOW":
                case "BLIZZARD":
                case "SNOWLIGHT":
                case "XMAS":
                    return 1;
                default: return 0.3f;
            }
        }

        /// <summary>
        /// Density of the air's haze, 1/m (scattering only): clear air sees ~20 km, fog a few hundred metres. Lights the camera
        /// ray by single scattering (sun shafts through trees and between towers).
        /// </summary>
        public static float HazeDensity(string weather)
        {
            switch ((weather ?? "").Trim().ToUpperInvariant())
            {
                case "EXTRASUNNY": return 5e-5f;
                case "CLEAR": return 8e-5f;
                case "CLOUDS": return 1.2e-4f;
                case "OVERCAST": return 2e-4f;
                case "CLEARING": return 2e-4f;
                case "RAIN": return 3e-4f;
                case "THUNDER": return 4e-4f;
                case "SMOG": return 5e-4f;
                case "FOGGY": return 2e-3f;
                case "SNOW":
                case "BLIZZARD":
                case "SNOWLIGHT":
                case "XMAS":
                    return 6e-4f;
                default: return 1e-4f;
            }
        }

        /// <summary>Rain on the ground: upward surfaces turn glossy (RayMaterials.WetSurface).</summary>
        public static bool Wet(string weather)
        {
            switch ((weather ?? "").Trim().ToUpperInvariant())
            {
                case "RAIN":
                case "THUNDER":
                    return true;
                default: return false;
            }
        }

        /// <summary>Haze per weather: smog and fog make a whiter, hazier sky.</summary>
        public static float Turbidity(string weather)
        {
            switch ((weather ?? "").Trim().ToUpperInvariant())
            {
                case "SMOG": return 5;
                case "FOGGY": return 6;
                default: return DefaultTurbidity;
            }
        }

        /// <summary>Sky radiance (cd/m²) towards dir, without the sun disc, moon or stars.</summary>
        public static Vector3 Radiance(Vector3 dir, Vector3 sunDir, float turbidity, float cloudiness)
        {
            return Scattered(dir, sunDir, turbidity, cloudiness) + NightGlow;
        }

        /// <summary>What RaySkyMap bakes (stars aside): the sky lit by the sun plus the sky lit by the moon.</summary>
        public static Vector3 MapRadiance(Vector3 dir, Vector3 sunDir, Vector3 moonDir, float moonPhase, float turbidity, float cloudiness)
        {
            return Radiance(dir, sunDir, turbidity, cloudiness) + Scattered(dir, moonDir, turbidity, cloudiness) * (MoonRatio * MoonPhaseFunction(moonPhase));
        }

        /// <summary>Sun illuminance (lux) on a surface facing the sun: ~100 000 lx at the zenith on a clear day, 0 below the horizon.</summary>
        public static Vector3 SunIlluminance(Vector3 sunDir, float turbidity, float cloudiness)
        {
            var s = SafeNormal(sunDir, Vector3.UnitZ);
            float c = Math.Clamp(cloudiness, 0, 1);
            return ClearSun(s, turbidity) * ((1 - c) * (1 - c));
        }

        /// <summary>Moon illuminance (lux): the sun's through the same atmosphere × MoonRatio × phase function (phase 1 = full, 0 = new).</summary>
        public static Vector3 MoonIlluminance(Vector3 moonDir, float phase)
        {
            var m = SafeNormal(moonDir, -Vector3.UnitZ);
            return ClearSun(m, DefaultTurbidity) * (MoonRatio * MoonPhaseFunction(phase));
        }

        /// <summary>Lambert-sphere phase function; phase = illuminated fraction (1 full, 0 new).</summary>
        public static float MoonPhaseFunction(float phase)
        {
            float k = Math.Clamp(phase, 0, 1);
            double a = Math.Acos(2 * k - 1); //phase angle: 0 at full
            return (float)Math.Max(0, (Math.Sin(a) + (Math.PI - a) * Math.Cos(a)) / Math.PI);
        }

        //---------------------------------------------------------------- the model

        private static Vector3 SafeNormal(Vector3 v, Vector3 fallback)
        {
            float l = v.Length();
            if (!(l > 1e-6f) || !float.IsFinite(l)) return fallback;
            return v / l;
        }

        /// <summary>Clear sun through the atmosphere: Beer–Lambert with a Kasten–Young air mass, redder near the horizon.</summary>
        private static Vector3 ClearSun(Vector3 s, float turbidity)
        {
            float sinH = s.Z;
            float vis = Math.Clamp((sinH + SunAngularRadius) / (2 * SunAngularRadius), 0, 1); //disc crossing the horizon
            if (vis <= 0) return Vector3.Zero;
            double hDeg = Math.Asin(Math.Clamp(Math.Max(sinH, 0), 0, 1)) * 180 / Math.PI;
            double m = 1.0 / (Math.Max(sinH, 0) + 0.50572 * Math.Pow(hDeg + 6.07995, -1.6364));
            double tau = 0.1 * Math.Max(turbidity, 1);
            return new Vector3(
                (float)(SunExtraterrestrialLux * Math.Exp(-tau * 0.65 * m)),
                (float)(SunExtraterrestrialLux * Math.Exp(-tau * 1.0 * m)),
                (float)(SunExtraterrestrialLux * Math.Exp(-tau * 1.6 * m))) * vis;
        }

        private static Vector3 Scattered(Vector3 dir, Vector3 lightDir, float turbidity, float cloudiness)
        {
            var d = SafeNormal(dir, Vector3.UnitZ);
            var s = SafeNormal(lightDir, Vector3.UnitZ);
            float T = Math.Clamp(turbidity, 1.7f, 10);
            float c = Math.Clamp(cloudiness, 0, 1);

            float elevDeg = (float)(Math.Asin(Math.Clamp(s.Z, -1, 1)) * 180 / Math.PI);
            float twilight = elevDeg >= 0 ? 1 : (float)Math.Exp(elevDeg); //e per degree below the horizon
            //the model is held at the horizon while the sun is below it
            var sh = new Vector3(s.X, s.Y, Math.Max(s.Z, 0));
            float hl = (float)Math.Sqrt(sh.X * sh.X + sh.Y * sh.Y);
            if (s.Z < 0) sh = hl > 1e-4f ? new Vector3(sh.X / hl, sh.Y / hl, 0) : Vector3.UnitX;
            float thetaS = (float)Math.Acos(Math.Clamp(sh.Z, 0, 1));

            //below the horizon: the horizon's radiance reflected by the ground
            float ground = 1;
            if (d.Z < 0) ground = 1 + (GroundAlbedo - 1) * Math.Clamp(-d.Z / 0.05f, 0, 1);
            float cosTheta = Math.Max(d.Z, 0.01f);
            float cosGamma = Math.Clamp(MathCompat.Dot(new Vector3(d.X, d.Y, cosTheta) / new Vector3(d.X, d.Y, cosTheta).Length(), sh), -1, 1);
            float gamma = (float)Math.Acos(cosGamma);

            //Preetham: zenith luminance (kcd/m²) and chromaticity
            double chi = (4.0 / 9.0 - T / 120.0) * (Math.PI - 2 * thetaS);
            double Yz = ((4.0453 * T - 4.9710) * Math.Tan(chi) - 0.2155 * T + 2.4192) * 1000.0;
            double t1 = thetaS, t2 = t1 * t1, t3 = t2 * t1, TT = T * T;
            double xz = TT * (0.00166 * t3 - 0.00375 * t2 + 0.00209 * t1) + T * (-0.02903 * t3 + 0.06377 * t2 - 0.03202 * t1 + 0.00394) + (0.11693 * t3 - 0.21196 * t2 + 0.06052 * t1 + 0.25886);
            double yz = TT * (0.00275 * t3 - 0.00610 * t2 + 0.00317 * t1) + T * (-0.04214 * t3 + 0.08970 * t2 - 0.04153 * t1 + 0.00516) + (0.15346 * t3 - 0.26756 * t2 + 0.06670 * t1 + 0.26688);

            double Y = Yz * Perez(cosTheta, gamma, thetaS, 0.1787 * T - 1.4630, -0.3554 * T + 0.4275, -0.0227 * T + 5.3251, 0.1206 * T - 2.5771, -0.0670 * T + 0.3703);
            double x = xz * Perez(cosTheta, gamma, thetaS, -0.0193 * T - 0.2592, -0.0665 * T + 0.0008, -0.0004 * T + 0.2125, -0.0641 * T - 0.8989, -0.0033 * T + 0.0452);
            double y = yz * Perez(cosTheta, gamma, thetaS, -0.0167 * T - 0.2608, -0.0950 * T + 0.0092, -0.0079 * T + 0.2102, -0.0441 * T - 1.6537, -0.0109 * T + 0.0529);
            var clear = XyYToRgb(x, y, Y) * twilight;

            //CIE overcast: L(θ) = Lz (1 + 2 cos θ) / 3, Lz = 9/(7π) × diffuse horizontal illuminance under the clouds
            double eh = 0.2 * (Luminance(ClearSun(s, T)) * Math.Max(s.Z, 0) + Math.PI * Yz * twilight);
            float lz = (float)(9.0 / (7.0 * Math.PI) * eh);
            float oc = lz * (1 + 2 * cosTheta) / 3;
            var overcast = new Vector3(oc, oc, oc);

            var r = clear * (1 - c) + overcast * c;
            return MathCompat.Max(r * ground, Vector3.Zero);
        }

        private static double Perez(double cosTheta, double gamma, double thetaS, double A, double B, double C, double D, double E)
        {
            double cg = Math.Cos(gamma), cs = Math.Cos(thetaS);
            double f = (1 + A * Math.Exp(B / cosTheta)) * (1 + C * Math.Exp(D * gamma) + E * cg * cg);
            double f0 = (1 + A * Math.Exp(B)) * (1 + C * Math.Exp(D * thetaS) + E * cs * cs);
            return f / f0;
        }

        private static Vector3 XyYToRgb(double x, double y, double Y)
        {
            if (!(y > 1e-6)) return Vector3.Zero;
            double X = x / y * Y, Z = (1 - x - y) / y * Y;
            return new Vector3(
                (float)Math.Max(0, 3.2406 * X - 1.5372 * Y - 0.4986 * Z),
                (float)Math.Max(0, -0.9689 * X + 1.8758 * Y + 0.0415 * Z),
                (float)Math.Max(0, 0.0557 * X - 0.2040 * Y + 1.0570 * Z));
        }

        public static float Luminance(Vector3 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
    }
}
