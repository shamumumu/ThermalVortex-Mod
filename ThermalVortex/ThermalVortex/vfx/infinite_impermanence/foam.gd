extends Node2D

# The foam paths use the original woodblock coordinates, with impact at (898, 577).
var time: float = 0.0

const INK := Color("152b40")
const BLUE := Color("244c64")
const ASAGI := Color("588693")
const JADE := Color("98b2a5")
const IVORY := Color("f1d3a1")
const PAPER := Color("ffeac1")

var _points := PackedVector2Array()
var _colors := PackedColorArray()
var _indices := PackedInt32Array()


func _draw() -> void:
	_points.clear()
	_colors.clear()
	_indices.clear()
	var t := time
	if t < -0.06 or t >= 0.96:
		return

	# Each knot records x, y, and the half width of the cut. The head
	# unrolls along the path, while the foot tears away independently.
	# Two unequal hooks rising behind the knuckles.
	_wave([Vector3(897,610,3), Vector3(903,538,17), Vector3(890,472,13),
		Vector3(873,423,16), Vector3(844,396,12), Vector3(812,392,8),
		Vector3(798,408,4), Vector3(805,418,1)], 0.015,0.274,0.66,6,1)
	_wave([Vector3(946,617,4), Vector3(891,587,26), Vector3(856,527,29),
		Vector3(813,477,23), Vector3(764,468,17), Vector3(730,491,10),
		Vector3(739,516,6), Vector3(761,511,1)], 0.0,0.196,0.528,7,1)

	# The lower hook folds back under the palm.
	_wave([Vector3(1084,554,1), Vector3(1009,607,22), Vector3(949,642,24),
		Vector3(880,657,19), Vector3(838,681,12), Vector3(811,682,8),
		Vector3(799,670,4), Vector3(807,660,0.4)], 0.025,0.188,0.482,9,-1,0.32)

	# Shoulder to claw. These start at the torn film, then peel *back*
	# along the arm as well as spilling out towards the left.
	_wave([Vector3(1129,482,1), Vector3(1064,506,16), Vector3(1011,553,20),
		Vector3(960,578,15), Vector3(923,571,7), Vector3(903,543,0.5)],
		0.028,0.153,0.4,14,1,0.45)
	_wave([Vector3(1132,501,1), Vector3(1070,536,18), Vector3(1005,586,34),
		Vector3(930,614,43), Vector3(875,610,34), Vector3(810,569,27),
		Vector3(760,553,19), Vector3(717,564,14), Vector3(702,589,9),
		Vector3(716,606,5), Vector3(736,596,1)], 0.0,0.225,0.588,2,1,0.33)

	# Three parallel claw marks lose their points at the break.
	for i in 3:
		var d := Vector2(22.0 * i, 12.0 * i)
		var a := smoothstep(-0.059 + 0.006 * i,0.018,t)
		var b := smoothstep(0.036,0.16 + 0.018 * i,t)
		if a > 0.0 and b < 1.0:
			var p := Vector2(974,537) + d
			var q := Vector2(866,624) + d + Vector2(-29,15) * b
			var mid := Vector2(886,582) + d
			var start := p.lerp(mid, b)
			var end := mid.lerp(q, a)
			var thick := (1.0 - b) * a
			_quill(start, mid, end, q, 6.0 * thick, INK, 0.96)
			_quill(start, mid, end, q, 4.8 * thick, IVORY, 1.0)
			_quill(start, mid, end, q, 2.3 * thick, PAPER, 1.0)

	# Detached drops leave in pairs, tangent to the four crests.
	_drop(Vector2(861,428),Vector2(722,696),160,0.151,0.805,5.2)
	_drop(Vector2(855,412),Vector2(760,691),124,0.175,0.728,3.3)
	_drop(Vector2(801,474),Vector2(667,684),115,0.096,0.633,6.2)
	_drop(Vector2(789,469),Vector2(697,663),90,0.109,0.553,3.5)
	_drop(Vector2(792,562),Vector2(652,678),89,0.112,0.519,5.3)
	_drop(Vector2(748,559),Vector2(654,674),53,0.150,0.462,3.2)
	_drop(Vector2(881,654),Vector2(703,704),42,0.069,0.381,6.0)
	_drop(Vector2(838,674),Vector2(749,712),32,0.128,0.319,3.7)
	if not _indices.is_empty():
		RenderingServer.canvas_item_add_triangle_array(get_canvas_item(), _indices, _points, _colors)


# Pair successive cross-sections into a strip. Wide ink strokes can curl
# back on themselves without needing to triangulate a concave silhouette.
func _pair(a: Vector2, b: Vector2, color: Color, first: bool) -> void:
	var k := _points.size()
	_points.append(a)
	_points.append(b)
	_colors.append(color)
	_colors.append(color)
	if not first:
		_indices.append(k-2)
		_indices.append(k-1)
		_indices.append(k)
		_indices.append(k)
		_indices.append(k-1)
		_indices.append(k+1)


func _sample(path: Array, u: float) -> Vector3:
	var last := path.size() - 1
	var f := clampf(u,0.0,1.0) * last
	var i := mini(int(f),last-1)
	var p: Vector3 = path[i]
	return p.cubic_interpolate(path[i+1],path[maxi(0,i-1)],path[mini(last,i+2)],f-i)


func _wave(path: Array, delay: float, open: float, life: float, seed: int, side: int, split: float = 0.0) -> void:
	var age := time - delay
	if age <= 0.0 or age >= life:
		return
	var speed := clampf(age / open,0.0,1.0)
	var front := split + (1.0 - split) * (1.0 - pow(1.0-speed, 1.55))
	var tear := smoothstep(open * 0.56, life, age)
	var back := split * (1.0 - smoothstep(0.0,0.128,age)) + 0.987 * tear
	var swell := smoothstep(0.0,0.049,age) * (1.0 - smoothstep(open*0.78,life,age))
	var opacity := 1.0 - smoothstep(life - 0.094, life, age)
	if front <= back or swell < 0.012:
		return
	var n := maxi(12, ceili(11.0 * (path.size() - 1) * (front - back)))
	var c := PackedVector2Array()
	var w := PackedVector2Array()
	for j in n+1:
		var k := float(j) / n
		var u := lerpf(back,front,k)
		var v := _sample(path,u)
		var p := Vector2(v.x,v.y)
		var weight := smoothstep(0.0,0.089,k) * smoothstep(0.0,0.088,1.0-k)
		p.x -= tear * (11.0 + seed * 0.6)
		p.y += (698.0 - p.y) * tear * tear * 0.38
		var phase := u * (path.size()-1) * 5.1 + seed - age*9.0
		var radius := maxf(0.0,v.z) * swell * weight
		radius *= 1.0 + 0.044*sin(phase) + 0.018*sin(phase*2.34)
		c.append(p)
		w.append(Vector2(radius,0.0))
	for j in n+1:
		var d := (c[mini(n,j+1)] - c[maxi(0,j-1)]).normalized()
		w[j] = Vector2(-d.y,d.x) * side * w[j].x

	# Indigo key block, carved current and warm paper on the outer lip.
	_cut(c,w,Color(INK,opacity),0.0,1.06,seed)
	_cut(c,w,Color(JADE,opacity),0.0,0.992,seed)
	_cut(c,w,Color(BLUE,opacity),-0.07,0.841,seed)
	_cut(c,w,Color(ASAGI,opacity),0.10,0.55,seed)
	_cut(c,w,Color(IVORY,opacity),0.72,0.32,seed)
	_cut(c,w,Color(PAPER,opacity),0.78,0.20,seed,0.07,0.96)
	_cut(c,w,Color(JADE,opacity),-0.72,0.06,seed,0.14,0.92)
	_cut(c,w,Color(INK,opacity),-0.26,0.046,seed+1,0.03,0.74)
	_cut(c,w,Color(IVORY,opacity),0.12,0.049,seed+2,0.29,0.93)
	# Keep a short comb of foam on the outside of each crest.
	for cut in 4:
		var index := n * (0.40 + cut*0.11 - back) / (front - back)
		if index < 1.0 or index >= n-1:
			continue
		var j := int(index)
		var d := w[j].lerp(w[j+1],index-j)
		var r := d.length()
		if r < 1.8:
			continue
		var f := (c[j+1] - c[j-1]).normalized() * r
		var p := c[j].lerp(c[j+1],index-j) + d * 0.74
		var h := 0.54 + 0.19 * sin(cut*2.4 + seed)
		var q := p + f*0.67 + d*h
		var b := q + f*0.50 - d*0.2
		var end := b - d*0.19 - f*0.12
		_quill(p,q,b,end,r*0.218,INK,opacity)
		_quill(p,q,b,end,r*0.18,PAPER,opacity)


func _cut(c: PackedVector2Array, w: PackedVector2Array, color: Color, lane: float, width: float,
		seed: int, start: float = 0.0, finish: float = 1.0) -> void:
	var n := c.size() - 1
	var first := int(n*start)
	var last := ceili(n*finish)
	for j in range(first,last+1):
		var k := float(j-first) / (last-first)
		var r := width
		var x := lane
		if finish < 1.0:
			r *= sin(k*PI)
			x += 0.081*sin(k*7.0+seed) + 0.029*sin(k*23.0+seed)
		elif lane > 0.4:
			r += 0.064*sin(k*n*0.52+seed)
		_pair(c[j] + w[j]*(x-r),c[j] + w[j]*(x+r),color,j == first)


func _quill(p: Vector2, q: Vector2, r: Vector2, end: Vector2, size: float, tone: Color, opacity: float) -> void:
	for j in 13:
		var k := j/12.0
		var c := p.bezier_interpolate(q,r,end,k)
		var d := p.bezier_derivative(q,r,end,k).normalized()
		var span := Vector2(-d.y,d.x) * size * sqrt(maxf(0.0,4.0*k*(1.0-k))) * (0.6 + k*0.65)
		_pair(c-span,c+span,Color(tone,opacity),j==0)


func _drop(p: Vector2, end: Vector2, rise: float, delay: float, duration: float, size: float) -> void:
	var k := (time - delay) / duration
	if k <= 0.0 or k >= 1.0:
		return
	var c := p.lerp(end,k) + Vector2(0,-4*rise*k*(1.0-k))
	var v := end - p + Vector2(0,4*rise*(2.0*k-1.0))
	var d := v.normalized()
	var r := size * smoothstep(0.0,0.07,k) * (1.0-smoothstep(0.66,1.0,k))
	var tail := c - d*r*(1.7 + v.length()*0.002)
	var middle := c + Vector2(-d.y,d.x)*r*0.25
	var tip := c + d*r*1.02
	_quill(tail,middle,c,tip,r*1.16,INK,0.89)
	_quill(tail,middle,c,tip,r,PAPER,1.0)
