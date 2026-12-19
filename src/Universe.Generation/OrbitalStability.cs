using System.Collections.Immutable;
using static Universe.Generation.StellarUnits;

namespace Universe.Generation;

/// <summary>Source G3.19.2 analytical checks. Findings are diagnostics and never modify a system.</summary>
public static class OrbitalStability
{
    public const double PlanetHill = 3.464101615, MoonHill = 4, PreferredHill = 8,
        MoonFraction = .35, ResonanceTolerance = .015;
    private const double GmSun = 1.32712440018e20;
    private static readonly (int P, int Q)[] ResonanceRatios = [(2,1),(3,2),(4,3),(5,3),(5,2),(3,1)];

    public static bool IsBelowBoundary(double a, double b) => a < b
        && b-a > 8*2.2204460492503131e-16*Math.Max(Math.Abs(a),Math.Abs(b));

    public static bool ValidateBoundaries()
    {
        foreach(double b in new[]{.08,.23782481002666858,.926350727413162,1.988353519719227,35d,200d})
            foreach(var (a, expected) in new[]{(b,false),(b*(1-2.2204460492503131e-16),false),(b*(1+2.2204460492503131e-16),false),(b*(1-1e-12),true),(b*(1+1e-12),false)})
                if(IsBelowBoundary(a,b)!=expected) return false;
        return true;
    }

    public static StabilityReport Audit(SecondarySystem system)
    {
        ArgumentNullException.ThrowIfNull(system);
        var source = system.Intrinsic;
        var nodes = BuildNodes(system);
        var issues = ImmutableArray.CreateBuilder<StabilityIssue>();
        var resonances = ImmutableArray.CreateBuilder<OrbitalResonance>();
        double? minPlanet = null, minMoon = null;
        foreach (var n in nodes.Where(n => n.Orbit is not null))
        {
            var o = n.Orbit!;
            if (!(o.SemiMajorAxisM > 0 && o.Eccentricity >= 0 && o.Eccentricity < 1 && o.GravitationalParameter > 0)
                || !double.IsFinite(o.SemiMajorAxisM + o.Eccentricity + o.GravitationalParameter + o.InclinationRadians + o.AscendingNodeRadians + o.PeriapsisRadians + o.MeanAnomalyRadians))
                issues.Add(new("invalid-orbit", [n.Id], null, null, StabilitySeverity.Reject));
        }
        void Pairs(List<OrbitalNode> group, OrbitalNode host, bool moon)
        {
            group.Sort((a,b) => a.Orbit!.SemiMajorAxisM.CompareTo(b.Orbit!.SemiMajorAxisM));
            for (int j=1;j<group.Count;j++)
            {
                var a=group[j-1]; var b=group[j]; var x=a.Orbit!; var y=b.Orbit!;
                double gap=y.SemiMajorAxisM*(1-y.Eccentricity)-x.SemiMajorAxisM*(1+x.Eccentricity);
                double hill=(x.SemiMajorAxisM+y.SemiMajorAxisM)/2*Math.Cbrt((a.MassSolar+b.MassSolar)/(3*host.MassSolar));
                double d=gap/hill, limit=moon?MoonHill:PlanetHill;
                if(moon) minMoon=minMoon is null?d:Math.Min(minMoon.Value,d); else minPlanet=minPlanet is null?d:Math.Min(minPlanet.Value,d);
                if(gap<=0) issues.Add(new("radial-overlap",[a.Id,b.Id],gap,0,StabilitySeverity.Reject));
                else if(d<limit) issues.Add(new("mutual-hill",[a.Id,b.Id],d,limit,StabilitySeverity.Reject));
                else if(d<PreferredHill) issues.Add(new("compact-pair",[a.Id,b.Id],d,PreferredHill,StabilitySeverity.Warning));
                double ratio=Math.Sqrt(Math.Pow(y.SemiMajorAxisM/x.SemiMajorAxisM,3)*x.GravitationalParameter/y.GravitationalParameter);
                foreach(var (p,q) in ResonanceRatios) if(Math.Abs(ratio/((double)p/q)-1)<ResonanceTolerance) resonances.Add(new([a.Id,b.Id],ratio,$"{p}:{q}"));
            }
        }
        var planets=nodes.Where(n=>n.Id.Length>1&&n.Id[0]=='P'&&int.TryParse(n.Id.AsSpan(1),out _)).ToList();
        if(planets.Count>0) Pairs(planets,nodes.Single(n=>n.Id==planets[0].ParentId),false);
        foreach(var (pidx, p) in source.Planets.Select((p,i)=>(i,p)))
        {
            string id=$"P{pidx+1}"; var n=nodes.Single(x=>x.Id==id); var host=nodes.Single(x=>x.Id==n.ParentId); var o=n.Orbit!;
            double hill=o.SemiMajorAxisM*(1-o.Eccentricity)*Math.Cbrt(n.MassSolar/(3*host.MassSolar)), outer=hill*MoonFraction;
            var sec=system.Planets.Single(x=>x.Planet.Ordinal==p.Ordinal);
            var moons=nodes.Where(x=>x.ParentId==id).ToList(); Pairs(moons,n,true);
            double pr=p.RadiusM, pd=(p.MassKg/5.9722e24)/Math.Pow(p.RadiusM/PlanetarySystemGenerator.EarthRadiusM,3);
            for(int j=0;j<sec.Satellites.Moons.Length;j++)
            {
                var l=sec.Satellites.Moons[j]; var m=moons[j]; var mo=m.Orbit!;
                double roche=2.44*pr*Math.Cbrt(pd/((l.MassKg/5.9722e24)/Math.Pow(l.RadiusM/PlanetarySystemGenerator.EarthRadiusM,3)));
                double q=mo.SemiMajorAxisM*(1-mo.Eccentricity), Q=mo.SemiMajorAxisM*(1+mo.Eccentricity), inner=Math.Max(roche,pr+l.RadiusM);
                if(q<inner) issues.Add(new("moon-roche",[m.Id],q,inner,StabilitySeverity.Reject));
                if(Q>outer) issues.Add(new("moon-hill",[m.Id],Q,outer,StabilitySeverity.Reject));
                if(sec.Satellites.Ring is { } ring && q-l.RadiusM<ring.OuterRadiusM) issues.Add(new("moon-ring-overlap",[m.Id],q-l.RadiusM,ring.OuterRadiusM,StabilitySeverity.Reject));
            }
            if(sec.Satellites.Ring is { } r)
            {
                double inner=r.InnerRadiusM/pr, ro=r.OuterRadiusM/pr;
                if(inner<=1||ro<=inner) issues.Add(new("ring-geometry",[id],inner,1,StabilitySeverity.Reject));
                if(r.OuterRadiusM>outer*pr) issues.Add(new("ring-hill",[id],r.OuterRadiusM,outer*pr,StabilitySeverity.Reject));
                double rocheProxy=sec.Satellites.RocheLimitM/pr; if(ro>rocheProxy) issues.Add(new("ring-roche-proxy",[id],ro,rocheProxy,StabilitySeverity.Warning));
            }
            if(source.Stellar.Multiple is { } multiple)
            {
                double lo=multiple.InnerBoundM/AuMetres, hi=multiple.OuterBoundM/AuMetres;
                double q=o.SemiMajorAxisM*(1-o.Eccentricity)/AuMetres,Q=o.SemiMajorAxisM*(1+o.Eccentricity)/AuMetres;
                if(IsBelowBoundary(q,lo)||IsBelowBoundary(hi,Q)) issues.Add(new("binary-bound",[id],IsBelowBoundary(q,lo)?q:Q,IsBelowBoundary(q,lo)?lo:hi,StabilitySeverity.Reject));
            }
        }
        return new(source.Stellar.Formation.Seed,planets.Count,nodes.Count(n=>n.Id.Contains(".L",StringComparison.Ordinal)),minPlanet,minMoon,issues.ToImmutable(),resonances.ToImmutable(),issues.All(x=>x.Severity!=StabilitySeverity.Reject));
    }

    /// <summary>Builds the archived hierarchical Keplerian architecture in source evaluation order.</summary>
    public static ImmutableArray<OrbitalNode> BuildNodes(SecondarySystem system)
    {
        ArgumentNullException.ThrowIfNull(system);
        return Build(system.Intrinsic, system.Planets);
    }

    private static ImmutableArray<OrbitalNode> Build(PlanetarySystem s, ImmutableArray<PlanetSecondaries> secondaries)
    {
        var rng=new LegacyMulberry32V1(LegacyMulberry32V1.CoerceSeed(s.Stellar.Formation.Seed)^0x173abcU);
        var nodes=new List<OrbitalNode>();
        OrbitalNode Add(string id,string? parent,double mass,OrbitalElements? orbit=null)=>AddNode(nodes,id,parent,mass,orbit);
        var stars=s.Stellar.Multiple?.Stars;
        double solar(double kg)=>kg/SolarMassKg;
        var total=stars is {Length:>0}?stars.Value.Sum(x=>solar(x.Properties.MassKg)):solar(s.Stellar.Primary.Properties.MassKg);
        Add("root",null,total);
        string host="A";
        if(stars is {Length:>1})
        {
            double m1=solar(stars.Value[0].Properties.MassKg),m2=solar(stars.Value[1].Properties.MassKg),m=m1+m2; string inner="root";
            if(stars.Value.Length==3)
            {
                double m3=solar(stars.Value[2].Properties.MassKg),mt=m+m3;
                var o=Elements(s.Stellar.Multiple!.OuterSeparationM??0,.05,mt,ref rng);
                Add("AB","root",m,o with {Factor=-m3/mt}); Add("C","root",m3,o with {Factor=m/mt}); inner="AB";
            }
            var innerOrbit=Elements(s.Stellar.Multiple!.SeparationM,s.Stellar.Multiple.Eccentricity,m,ref rng);
            Add("A",inner,m1,innerOrbit with {Factor=-m2/m}); Add("B",inner,m2,innerOrbit with {Factor=m1/m});
            host=s.Stellar.Multiple.Mode=="P"?inner:"A";
        }
        else Add("A","root",total);
        foreach(var (i,p) in s.Planets.Select((p,i)=>(i,p)))
        {
            string id=$"P{i+1}"; double mass=p.MassKg/5.9722e24/332946;
            Add(id,host,mass,Elements(p.OrbitM,0,nodes.Single(n=>n.Id==host).MassSolar+mass,ref rng));
            var sec=secondaries.SingleOrDefault(x=>x.Planet.Ordinal==p.Ordinal);
            if(sec is null) continue;
            foreach(var moon in sec.Satellites.Moons)
            {
                double mm=moon.MassKg/5.9722e24/332946;
                Add(id+$".L{moon.Ordinal+1}",id,mm,Elements(moon.OrbitM,0,mass+mm,ref rng));
            }
        }
        return nodes.ToImmutableArray();
    }
    private static OrbitalNode AddNode(List<OrbitalNode> nodes,string id,string? parent,double mass,OrbitalElements? orbit)
    { double factor=orbit?.Factor??1; if(orbit is not null) orbit=orbit with {Factor=1}; var n=new OrbitalNode(id,parent,mass,orbit,factor); nodes.Add(n); return n; }
    private static OrbitalElements Elements(double a,double e,double m,ref LegacyMulberry32V1 rng)=>new(a,e,GmSun*m,rng.NextDouble()*.03,rng.NextDouble()*Math.Tau,rng.NextDouble()*Math.Tau,rng.NextDouble()*Math.Tau,1);
}

public enum StabilitySeverity { Reject, Warning }
public sealed record OrbitalElements(double SemiMajorAxisM,double Eccentricity,double GravitationalParameter,double InclinationRadians,double AscendingNodeRadians,double PeriapsisRadians,double MeanAnomalyRadians,double Factor=1);
public sealed record OrbitalNode(string Id,string? ParentId,double MassSolar,OrbitalElements? Orbit,double Factor=1);
public sealed record StabilityIssue(string Code,ImmutableArray<string> Ids,double? Value,double? Limit,StabilitySeverity Severity);
public sealed record OrbitalResonance(ImmutableArray<string> Ids,double Ratio,string Target);
public sealed record StabilityReport(double Seed,int Planets,int Moons,double? MinPlanet,double? MinMoon,ImmutableArray<StabilityIssue> Issues,ImmutableArray<OrbitalResonance> Resonances,bool Pass);
