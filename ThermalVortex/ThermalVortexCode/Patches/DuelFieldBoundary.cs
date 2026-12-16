using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using ThermalVortex.ThermalVortexCode.MonsterField;
using ThermalVortex.ThermalVortexCode.Powers;

namespace ThermalVortex.ThermalVortexCode.Patches;

/// <summary>
/// Reads the actual shared field after layout. The hit boxes, slot order, and
/// all capacity calculations remain owned by the existing combat UI and rules.
/// </summary>
internal sealed class DuelFieldBoundary : IDisposable
{
    private readonly record struct Rules(int Members, int Sunk, int Expanded, int Temporary,
        int Pending, bool Unlimited, float Speed)
    {
        internal static Rules Read(Player player)
        {
            var members = SharedMonsterField.GetMembers(player);
            var sunk = 0;
            var expanded = 0;
            var temporary = 0;
            var pending = 0;
            foreach (var member in members)
            {
                if (member.Creature is not { } actor) continue;
                sunk += actor.GetPower<SinkingLandPower>()?.Amount ?? 0;
                expanded += actor.GetPower<DimensionalExpansionPower>()?.Amount ?? 0;
                if (actor.GetPower<OverloadedSummonSlotPower>() is not { } load) continue;
                temporary += Math.Max(0, load.MonsterFieldCapacityBonus);
                pending += load.PendingResolutionCount;
            }
            var speed = SaveManager.Instance?.PrefsSave?.FastMode switch
            {
                FastModeType.Instant => 0f,
                FastModeType.Fast => 2f,
                _ => 1f
            };
            return new Rules(members.Count, sunk, expanded, temporary, pending,
                MonsterFieldService.IsCapacityLimitIgnored(player), speed);
        }
    }

    private readonly record struct Tile(Rect2 Rect, Texture2D Stone, BoundaryMark Origin);
    private readonly List<DuelBoundaryArt> _trim = [];
    private Tile[] _tiles = [];
    private Rules _rules;
    private int _capacity = -1;
    private int _owedBreaks;
    private bool _disabled;

    internal bool HasChanged(Player player)
    {
        if (_disabled) return false;
        try { return _rules != Rules.Read(player); }
        catch (Exception error) { Disable(error); return false; }
    }

    internal void Refresh(Player player, Control root, Control overlay,
        IReadOnlyList<PanelContainer> slots, int capacity, int columns, Vector2 size, int gap, bool forceLayout, bool resized)
    {
        if (_disabled) return;
        try
        {
            var next = Rules.Read(player);
            var n = slots.Count;
            if (!forceLayout && next == _rules && _tiles.Length == n && capacity == _capacity)
                return;

            var sameField = _capacity >= 0 && next.Members == _rules.Members;
            var animate = sameField && !resized && next.Speed > 0;
            var transform = overlay.GetGlobalTransformWithCanvas().AffineInverse() * root.GetGlobalTransformWithCanvas();
            var tiles = new Tile[n];
            var origins = new BoundaryMark[n];
            if (sameField)
                for (var i = 0; i < Math.Min(_capacity, capacity); i++)
                    origins[i] = _tiles[i].Origin;

            // Retain each extension's own trim if a later card appends another
            // kind of slot. This never treats placement reservations as tiles.
            SyncOrigins(origins, capacity, BoundaryMark.Temporary, next.Temporary);
            SyncOrigins(origins, capacity, BoundaryMark.Expanded, next.Expanded);

            // Capacity can shrink one notification before the doomed monster
            // leaves. Only shatter an old visible tile when it actually vanishes.
            // Transferring overload debt to SinkingLand does not pay a second time.
            if (!animate) _owedBreaks = 0;
            else if (capacity < _capacity && (next.Sunk > _rules.Sunk || next.Pending < _rules.Pending))
                _owedBreaks += _capacity - capacity;
            if (animate)
            {
                for (var i = _tiles.Length-1; i >= n; --i)
                {
                    var paid = _owedBreaks > 0;
                    if (paid) _owedBreaks--;
                    if (!paid && i < _capacity) continue;
                    Burst(overlay, _tiles[i], paid ? BoundaryMark.Break : BoundaryMark.Retract,
                        next.Speed, Math.Min(.18f, (_tiles.Length-i-1)*.045f), root.ZIndex);
                }
            }
            _owedBreaks = Math.Min(_owedBreaks, Math.Max(0, n-capacity));

            ClearTrim();
            var warningFrom = next.Pending > 0 ? Math.Max(0, n-OverloadedSummonSlotPower.SlotsToDestroyAtTurnEnd) : n;
            for (var i = 0; i < n; i++)
            {
                var pos = new Vector2(i%columns*(size.X+gap), i/columns*(size.Y+gap));
                var texture = slots[i].GetNodeOrNull<Sprite2D>("DuelSocket")?.Texture;
                var tile = new Tile(transform * new Rect2(pos,size), texture, origins[i]);
                tiles[i] = tile;
                var mark = i >= capacity ? BoundaryMark.Beyond : origins[i];
                if (i >= warningFrom) mark |= BoundaryMark.Warning;
                if (i == n-1 && next.Unlimited) mark |= BoundaryMark.Extend;
                if (i == capacity-1 && next.Sunk > 0) mark |= BoundaryMark.Scar;
                if (mark != 0) Trim(slots[i], size, mark, next.Speed);
                if (!animate) continue;
                // Growing slots still exist. Bind the effect to the socket's
                // plane, below the card, HP and trim, even on a rapid summon.
                var burst = i >= _capacity && i < capacity && next.Expanded > _rules.Expanded ? BoundaryMark.Rift
                    : i >= _capacity && i < capacity && next.Temporary > _rules.Temporary ? BoundaryMark.Charge
                    : i >= _tiles.Length && i >= capacity ? BoundaryMark.Unfold : (BoundaryMark)0;
                if (burst != 0)
                    slots[i].AddChild(new DuelBoundaryArt
                    {
                        Name = "Boundary" + burst, Mark = burst, Speed = next.Speed, Stone = texture,
                        Scale = size / new Vector2(72,100)
                    });
            }
            if (n == 0 && (next.Unlimited || next.Sunk > 0))
                Trim(root, new Vector2(72,100), BoundaryMark.Empty
                    | (next.Unlimited ? BoundaryMark.Extend : BoundaryMark.Scar), next.Speed);
            _tiles = tiles;
            _rules = next;
            _capacity = capacity;
        }
        catch (Exception error) { Disable(error); }
    }

    private static void SyncOrigins(BoundaryMark[] origins, int capacity, BoundaryMark type, int desired)
    {
        for (var i=0; i<capacity; ++i)
            if (origins[i] == type && desired-- <= 0)
                origins[i] = 0;
        for (var i=capacity-1; i>=0 && desired>0; --i)
        {
            if (origins[i] != 0) continue;
            origins[i] = type;
            desired--;
        }
    }

    private void Trim(Control parent, Vector2 size, BoundaryMark mark, float speed)
    {
        var art = new DuelBoundaryArt
        {
            Name = "DuelBoundary", Mark = mark, Speed = speed,
            Scale = size / new Vector2(72,100), ZIndex = 2
        };
        _trim.Add(art);
        parent.AddChild(art);
    }

    private static void Burst(Control overlay, Tile tile, BoundaryMark mark, float speed, float delay, int fieldZ)
    {
        var art = new DuelBoundaryArt
        {
            Name = "Boundary" + mark, Mark = mark, Speed = speed, Age = -delay,
            Stone = tile.Stone, Position = tile.Rect.Position,
            // A new slot or a wrapped neighbour can occupy a fragment's path.
            Scale = tile.Rect.Size / new Vector2(72,100), ZAsRelative = false, ZIndex = fieldZ
        };
        overlay.AddChild(art);
    }

    private void Disable(Exception error)
    {
        MainFile.Logger.Info("Duel field boundary unavailable: " + error.Message);
        _disabled = true;
        Dispose();
    }

    private void ClearTrim()
    {
        foreach (var art in _trim)
        {
            if (!GodotObject.IsInstanceValid(art) || art.IsQueuedForDeletion()) continue;
            art.Hide();
            art.GetParent()?.RemoveChild(art);
            art.QueueFree();
        }
        _trim.Clear();
    }

    public void Dispose()
    {
        ClearTrim();
        _tiles = [];
    }
}

[Flags]
internal enum BoundaryMark
{
    Expanded = 1, Temporary = 2, Warning = 4, Beyond = 8, Extend = 16, Scar = 32, Empty = 64,
    Break = 128, Retract = 256, Rift = 512, Charge = 1024, Unfold = 2048
}

// Node2D cannot intercept the slot's mouse, drag, controller or inspection events.
internal sealed partial class DuelBoundaryArt : Node2D
{
    internal BoundaryMark Mark;
    internal Texture2D Stone;
    internal float Age;
    internal float Speed;
    private Sprite2D _opening;
    private const float OpenTime = .38f;
    private static readonly Color Ink = new("241825"), Crust = new("8e542c"), Copper = new("ffc064"),
        Coal = new("d64531"), Blue = new("48c8ff"), Ice = new("cdffff"), Purple = new("b692ff"),
        Ember = new("ff7025"), Gold = new("ffe69d"), Violet = new("8a48f9"), Pearl = new("f1dbff");
    private bool Has(BoundaryMark flag) => (Mark & flag) != 0;
    private static Color Fade(Color c,float alpha) => new(c.R,c.G,c.B,Mathf.Clamp(alpha,0,1));

    public override void _Ready()
    {
        if (Speed == 0 || Mark == BoundaryMark.Scar)
        {
            SetProcess(false);
            return;
        }
        // Clip a temporary copy. Leave the original's texture, scale, pivot
        // and all input rectangles untouched. A resize can remove us early.
        if (Mark == BoundaryMark.Rift && Stone is not null
            && GetParent()?.GetNodeOrNull<Sprite2D>("DuelSocket") is { Visible: true } socket)
        {
            _opening = socket;
            socket.Hide();
        }
    }

    public override void _ExitTree() => RestoreSocket();

    private void RestoreSocket()
    {
        if (_opening is not null && IsInstanceValid(_opening) && !_opening.IsQueuedForDeletion())
            _opening.Show();
        _opening = null;
    }

    public override void _Process(double delta)
    {
        var transient = (int)Mark >= (int)BoundaryMark.Break;
        if (!transient && !IsVisibleInTree()) return;
        Age += (float)delta * Speed;
        if (transient && (Age >= .66f || SaveManager.Instance?.PrefsSave?.FastMode == FastModeType.Instant))
        {
            RestoreSocket();
            QueueFree();
            return;
        }
        if (_opening is not null && Age >= OpenTime)
            RestoreSocket();
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Age < 0) return;
        if (Mark == BoundaryMark.Break) { Collapse(); return; }
        if ((int)Mark >= (int)BoundaryMark.Retract) { Rift(); return; }

        var glow = .73f+.25f*Mathf.Sin(Age*3.2f);
        var edge = Has(BoundaryMark.Empty) ? 0 : 72;
        if (Has(BoundaryMark.Expanded|BoundaryMark.Temporary|BoundaryMark.Beyond))
        {
            var color = Has(BoundaryMark.Temporary) ? Copper : Has(BoundaryMark.Beyond) ? Purple : Blue;
            for (var side=0; side<2; side++)
            {
                Vector2 Rim(float x,float y) => new(side==0 ? x : 72-x, y);
                ReadOnlySpan<Vector2> rail = [Rim(1,19),Rim(1,31),Rim(-1,36),Rim(-1,65),Rim(1,70),Rim(1,81)];
                DrawPolyline(rail,Ink,4f,true);
                DrawPolyline(rail,Fade(color,glow),1.8f,true);
                if (Has(BoundaryMark.Temporary))
                {
                    for (var i=0;i<4;i++)
                        DrawLine(Rim(-2,37+8*i),Rim(3,41+8*i),Coal,2.4f,true);
                }
                else
                {
                    var y = 37+28*((Age*.35f+side*.5f)%1);
                    DrawLine(Rim(-1,y-4),Rim(-1,y+4),Ice,2.2f,true);
                }
            }
        }
        if (Has(BoundaryMark.Temporary))
            Overload();
        if (Has(BoundaryMark.Warning))
        {
            // Warn the next rightmost three *visible* slots, including empty
            // ones. The hazard line is outside both the HP digits and the bar.
            ReadOnlySpan<Vector2> strip = [new(8,99),new(27,99),new(33,102),new(39,102),new(45,99),new(64,99)];
            DrawPolyline(strip,Ink,5f,true);
            DrawPolyline(strip,Fade(Coal,glow),2.8f,true);
            DrawLine(new(33,98),new(36,101),Copper,1.6f,true);
            DrawLine(new(36,101),new(39,98),Copper,1.6f,true);
        }
        if (Has(BoundaryMark.Scar))
        {
            ReadOnlySpan<Vector2> scar = [new(edge-1,57),new(edge+3,64),new(edge-3,69),
                new(edge+2,76),new(edge,85),new(edge-4,94)];
            DrawPolyline(scar,Ink,4,true);
            DrawPolyline(scar,Crust,2.1f,true);
        }
        if (Has(BoundaryMark.Extend))
            Extension(edge);
    }

    private void Lit(ReadOnlySpan<Vector2> path, Color tint, Color core, float alpha, float width)
    {
        DrawPolyline(path,Fade(tint,alpha*.18f),width*6,true);
        DrawPolyline(path,Fade(tint,alpha*.73f),width*2.6f,true);
        DrawPolyline(path,Fade(core,alpha),width,true);
    }

    private void Overload()
    {
        // Outer copper brackets leave the portrait inset and the lower
        // warning stripe free, including on occupied temporary tiles.
        var light = .78f+.15f*Mathf.Sin(Age*12.6f)+.07f*Mathf.Cos(Age*25);
        for (var side=0;side<2;side++)
        for (var end=0;end<2;end++)
        {
            Vector2 Rim(float x,float y) => new(side==0 ? x : 72-x,end==0 ? y : 100-y);
            var length = end==0 ? 21 : 9;
            ReadOnlySpan<Vector2> cap = [Rim(-2,19),Rim(-2,8),Rim(8,-2),Rim(length,-2),
                Rim(length-3,2),Rim(4,7),Rim(2,17),Rim(-2,19)];
            DrawColoredPolygon(cap[..^1],Crust,default,null);
            DrawPolyline(cap,Ink,1.4f,true);
            ReadOnlySpan<Vector2> rim = [Rim(-1,14),Rim(-1,8),Rim(8,-1),Rim(length-1,-1)];
            DrawPolyline(rim,Copper,1.45f,true);
            DrawCircle(Rim(2,8),2,Ink);
            DrawCircle(Rim(2,8),1.35f,Fade(Gold,light));
        }
        ReadOnlySpan<Vector2> top = [new(22,0),new(26,4),new(31,2),new(34,4),new(42,1),new(47,3),new(50,0)];
        ReadOnlySpan<Vector2> right = [new(72,44),new(68,49),new(71,53),new(69,60),new(72,65)];
        ReadOnlySpan<Vector2> left = [new(0,54),new(4,60),new(1,63),new(4,73),new(1,78)];
        Lit(top, Ember, Gold, light, 1);
        Lit(right, Ember, Gold, light, 1);
        Lit(left, Ember, Gold, light, 1);
    }

    private void Extension(int edge)
    {
        // A seam continuous at both ends with drifting motes on the far side.
        Span<Vector2> seam = stackalloc Vector2[29];
        for (var side=-1;side<=1;side+=2)
        {
            for (var i=0;i<seam.Length;i++)
            {
                var u = 2f*i/(seam.Length-1)-1;
                var gap = 4.1f+1.6f*Mathf.Sin(7.5f*u+3.77f*Age);
                seam[i]=new Vector2(edge+6+(1-u*u)*(3+side*gap),50+52*u);
            }
            Lit(seam,Violet,Pearl,.84f,1.2f);
        }
        for (var i=0;i<3;i++)
        {
            var x=edge+18+i*7;
            ReadOnlySpan<Vector2> arrow = [new(x,43),new(x+5,50),new(x,57)];
            Lit(arrow,Violet,Pearl,.62f+.36f*Mathf.Cos(Age*5-i*1.96f),1.5f);
        }
        for (var i=0;i<9;i++)
        {
            var u = (Age*.4f+i*.618f)%1;
            var pt = new Vector2(edge+11+u*(14+i*7%19),6+i*41%78+9*u);
            var brightness = Mathf.Sin(u*Mathf.Pi);
            DrawLine(pt-Vector2.Up*2,pt+Vector2.Up*2,Fade(Purple,brightness),1.1f,true);
            DrawCircle(pt,1.05f,Fade(Pearl,brightness));
        }
    }

    private void Rift()
    {
        var p = Mathf.Clamp(Age/.59f,0,1);
        var k = 1-p;
        var distance = Mark == BoundaryMark.Retract ? 31*k*k : 34*(1-k*k);
        if (Mark == BoundaryMark.Rift)
        {
            var open = Mathf.SmoothStep(.06f,OpenTime,Age);
            distance = 1+36*open;
            if (_opening is not null && open>0)
            {
                // 72 x 100 plinth in the 100 x 146 overscan texture.
                var crop = new Vector2(Stone.GetSize().X*open,Stone.GetSize().Y);
                DrawTextureRectRegion(Stone,new Rect2(36-50*open,-32,100*open,146),
                    new Rect2((Stone.GetSize()-crop)*.5f,crop));
            }
        }
        var tint = Mark == BoundaryMark.Rift ? Blue : Mark == BoundaryMark.Charge ? Copper : Purple;
        for (var sign=-1;sign<=1;sign+=2)
        {
            var x = 36+distance*sign;
            ReadOnlySpan<Vector2> fissure = [new(36+distance*.55f*sign,2),new(x,19),new(x-3*sign,32),
                new(x+2*sign,51),new(x-4*sign,65),new(x,76),new(36+distance*.5f*sign,97)];
            DrawPolyline(fissure,Fade(tint,k*.21f),11,true);
            DrawPolyline(fissure,Fade(tint,k),4,true);
            DrawPolyline(fissure,Fade(Ice,k),1.3f,true);
            for (var j=0;j<6;j++)
            {
                var pt = new Vector2(x+sign*p*(3+j%3*4),14+j*14-p*18);
                DrawLine(pt,pt+new Vector2(sign*2,-4),Fade(tint,k),1.4f,true);
            }
        }
    }

    private void Collapse()
    {
        // Sample the removed stone, never its former occupant or its HP.
        // Adjacent shards initially share a jagged seam; each then tumbles
        // independently under gravity into the dark space below the rim.
        var p = Mathf.Clamp(Age/.64f,0,1);
        var opacity = 1-Mathf.SmoothStep(.38f,1,p);
        static Vector2 Corner(int x,int y) => new(x*24+(x is 0 or 3 ? 0 : ((x*3+y*7)%11)-5),
            y*25+(y is 0 or 4 ? 0 : ((x*7+y*2)%11)-5));
        Span<Vector2> points = stackalloc Vector2[4];
        Span<Vector2> uv = stackalloc Vector2[4];
        Span<Color> colors = stackalloc Color[4];
        for(var row=0;row<4;row++)
        for(var col=0;col<3;col++)
        {
            points[0]=Corner(col,row);
            points[1]=Corner(col+1,row);
            points[2]=Corner(col+1,row+1);
            points[3]=Corner(col,row+1);
            var seed = (row*3+col)*7;
            var start = Mathf.Clamp((p-.10f-.025f*(seed%6))/.78f,0,1);
            var pivot = (points[0]+points[2])*.5f;
            var drift = new Vector2((col-1)*15+seed%13-6, (60+seed%35)*start-8-seed%12)*start;
            for (var j=0;j<4;j++)
            {
                // DuelSocket's template origin is at 14,32 on a 100 × 146 canvas.
                uv[j] = (points[j]+new Vector2(14,32))/new Vector2(100,146);
                points[j] = pivot+drift+(points[j]-pivot).Rotated((seed%9-4)*.48f*start);
                colors[j] = Fade(Stone is null ? Crust : Colors.White,opacity);
            }
            DrawPolygon(points,colors,uv,Stone);
            DrawLine(points[0],points[1],Fade(Copper,opacity*(1-p)),1.6f,true);
            DrawLine(points[0],points[3],Fade(Crust,opacity),1.4f,true);
            DrawCircle(pivot+drift*1.25f,1+seed%3,Fade(Copper,opacity*.85f));
        }
        var heat = 1-Mathf.SmoothStep(.08f,.55f,p);
        if (heat>0)
        {
            ReadOnlySpan<Vector2> crack = [new(20,1),new(32,29),new(28,38),new(40,46),
                new(32,59),new(41,68),new(33,98)];
            ReadOnlySpan<Vector2> fork = [new(40,46),new(53,40),new(58,42),new(72,25)];
            Lit(crack,Ember,Gold,heat,1.65f);
            Lit(fork,Ember,Gold,heat,1.1f);
        }
        for(var i=0;i<18;i++)
        {
            var x=36+(i*19%37-18)*(1.8f+2*p);
            var y=14+i*41%73+93*p*p-41*p;
            var pt=new Vector2(x,y);
            DrawLine(pt,pt+new Vector2(i%5-2,2+i%3),Fade(i%3==0?Gold:Copper,opacity),1+i%2,true);
        }
    }
}
