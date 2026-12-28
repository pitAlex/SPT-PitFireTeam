// Execute the production lane decisions against known hit sequences, without starting Unity.
#nullable enable annotations
#nullable disable warnings
using System;
using System.Linq;

public class PhysicsBufferChecks
{
    internal record struct Vector3(float x, float y, float z)
    {
        public float sqrMagnitude => x*x + y*y + z*z;
        public float magnitude => MathF.Sqrt(sqrMagnitude);
        public static float Distance(Vector3 a, Vector3 b) => (a-b).magnitude;
        public static Vector3 up => new(0,1,0);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x,a.y+b.y,a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x,a.y-b.y,a.z-b.z);
        public static Vector3 operator *(Vector3 a, float b) => new(a.x*b,a.y*b,a.z*b);
        public static Vector3 operator /(Vector3 a, float b) => a*(1/b);
    }
    private static class Mathf
    {
        public static int Clamp(int x,int min,int max) => Math.Clamp(x,min,max);
        public static int CeilToInt(float x) => (int)Math.Ceiling(x);
        public static int Min(int a,int b) => Math.Min(a,b);
    }
    private record struct Ray(Vector3 Origin, Vector3 Direction);
    private record struct RaycastHit(Collider collider, Vector3 point);
    private record Collider(string name, bool Soft)
    {
        public Collider gameObject => this;
        public int layer => 1;
    }
    internal struct LayerMask { public static string LayerToName(int _) => "test"; }
    private static class LayersMaskController
    {
        public static LayerMask HighPolyWithTerrainMaskAI => default;
        public static LayerMask AI => default;
    }
    private class Sensor { public LayerMask Mask => default; }
    private class BotOwner { public Sensor LookSensor => null; public Vector3 Position => default; }
    private class EnemyInfo { }
    private class Weapon { }
    private readonly BotOwner botOwner = new();
    private static Weapon GetActiveOrEquippedGrenadeLauncher(BotOwner _) => new();
    private static float GetGrenadeLauncherMuzzleVelocity(Weapon _) => 40f;
    private static float GetGrenadeLauncherArcImpactTolerance(Weapon _, float radius) => 1f;
    private static Vector3 GetGrenadeLauncherSuppressAimPoint(BotOwner _,Vector3 from,Vector3 to) => to + Vector3.up;
    private static bool IsFinite(Vector3 point) => float.IsFinite(point.sqrMagnitude);
    private static bool IsSoftFoliageCollider(Collider collider) => collider.Soft;
    private static Vector3 GetEnemyCurrentPosition(EnemyInfo _) => Target;
    private static readonly Vector3 Target = new(20,0,0);

    private class Il2CppStructArray<T>(int length)
    {
        private readonly T[] items = new T[length];
        public int Length => items.Length;
        public T this[int index] { get => items[index]; set => items[index] = value; }
    }
    private class Il2CppReferenceArray<T>(int length) : Il2CppStructArray<T>(length) { }
    private static class Physics
    {
        public static RaycastHit[] Hits = [];
        public static Collider[] Overlaps = [];
        public static int RaycastNonAlloc(Ray ray, Il2CppStructArray<RaycastHit> buffer, float distance, LayerMask mask)
        {
            int count = Math.Min(Hits.Length,buffer.Length);
            for (int i=0; i<count; i++) buffer[i]=Hits[i];
            return count;
        }
        public static int OverlapCapsuleNonAlloc(Vector3 start, Vector3 end, float radius, Il2CppReferenceArray<Collider> buffer, LayerMask mask)
        {
            for (int i=0; i<Overlaps.Length; i++) buffer[i]=Overlaps[i];
            return Overlaps.Length;
        }
    }

    /* PRODUCTION */

    public static void Run()
    {
        var fixture = new PhysicsBufferChecks();
        var bush = new RaycastHit(new Collider("bush",true),new Vector3(3,0,0));
        var wall = new RaycastHit(new Collider("wall",false),new Vector3(4,0,0));
        var impact = new RaycastHit(wall.collider,Target);
        void Check(string name, bool soft, bool arc, params RaycastHit[] hits)
        {
            Physics.Hits=hits;
            if (IsSoftObstructedSuppressionLane(default,Target,default)!=soft) throw new Exception(name+" foliage");
            if (TryHasGrenadeLauncherArcLane(fixture.botOwner,default,Target,default,10f,out var why)!=arc)
                throw new Exception(name+" arc "+why);
        }
        Check("clear",false,true);
        Check("wall after bush",false,false,bush,wall);
        Check("ignore stale second hit",true,true,bush);
        Check("wall before bush",false,false,wall,bush);
        Check("ignore target surface",true,true,impact,bush);
        Check("surface alone",false,true,impact);
        Check("full arc buffer",true,false,Enumerable.Repeat(bush,GrenadeLauncherArcLaneMaxHitsPerSegment).ToArray());
        Check("full lane buffer",false,false,Enumerable.Repeat(bush,SoftSuppressionLaneMaxHits).ToArray());
        Physics.Hits=[];
        Physics.Overlaps=[bush.collider,wall.collider];
        if (!fixture.HasConfirmedCloseSuppressFoliage(new EnemyInfo(),Target,default)) throw new Exception("missing bush");
        if (fixture.closeSuppressFoliageBuffer[0]!=null || fixture.closeSuppressFoliageBuffer[1]!=null) throw new Exception("retained collider");
        Physics.Overlaps=[wall.collider];
        if (fixture.HasConfirmedCloseSuppressFoliage(new EnemyInfo(),Target,default)) throw new Exception("wall counted as bush");
        Console.WriteLine("Passed 19 launcher, suppression and close foliage checks with controlled hit buffers.");
    }
}
