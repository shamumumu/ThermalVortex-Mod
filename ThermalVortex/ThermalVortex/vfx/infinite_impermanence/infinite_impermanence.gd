extends Node2D

# The combat host supplies two independent clocks. Hold the ink at the end
# of the first stroke until this particular enemy really loses its move.
const PAW := "res://ThermalVortex/vfx/infinite_impermanence/paw.png"
const IMPACT := 0.095
static var paw_texture: Texture2D
@onready var claw: Sprite2D = $Claw
@onready var wave = $Foam
var _growth := 0.0
var _cut := 0.0
var _span := 0.0


func _ready() -> void:
	# At normal size the printed claw occupies only 9% of its source width.
	if paw_texture == null:
		var image := Image.load_from_file(PAW)
		if image != null and not image.is_empty():
			image.fix_alpha_edges()
			image.generate_mipmaps()
			paw_texture = ImageTexture.create_from_image(image)
		else:
			paw_texture = load(PAW)
	claw.texture = paw_texture
	wave.scale = Vector2.ONE * 0.316
	wave.position = Vector2(-38,5) - Vector2(898,577) * wave.scale


func seal(age: float, span: float) -> void:
	var growth := smoothstep(0.0,0.10,age)
	if is_equal_approx(growth,_growth) and absf(span-_span) < 0.5:
		return
	_growth = growth
	_span = span
	queue_redraw()


func burst(age: float) -> void:
	_growth = 1.0
	_cut = smoothstep(0.083,0.21,age)
	var u := smoothstep(0.0,0.10,age)
	var v := smoothstep(0.097,0.234,age)
	claw.visible = age < 0.237
	claw.position = Vector2(28.0-96.0*u-13.0*v,-12.0+32.0*u+7.0*v)
	claw.scale = Vector2.ONE * (0.049+0.038*u)
	claw.rotation = -0.41+0.29*u
	claw.material.set_shader_parameter("reach",u)
	claw.material.set_shader_parameter("broken",v)
	wave.visible = true
	wave.time = (age-IMPACT)*3.44
	wave.modulate.a = 1.0-smoothstep(0.24,0.30,age)
	wave.queue_redraw()
	queue_redraw()


func stroke(start:float,end:float,r:float,z:float,ink:Color,center:Vector2) -> void:
	if end-start < 0.001 or z < 0.05:
		return
	var path := PackedVector2Array()
	for i in 35:
		var s := lerpf(start,end,i/34.0)
		path.append(center+Vector2(cos(s)*(r+_span*0.5),sin(s)*r*0.964))
	draw_polyline(path,ink,z,true)


func _draw() -> void:
	var a := _growth*(1.0-_cut)
	if a < 0.01:
		return
	var r := 44.0+6.0*sin(_growth*PI)+5.0*_cut
	var c := Vector2(5.0*_cut,-6.0*_cut)
	draw_set_transform(c,0.0,Vector2(1.0+_span*0.5/r,1.0))
	draw_circle(Vector2.ZERO,r,Color(0.08,0.39,0.52,0.16*a),true,-1,true)
	draw_set_transform(Vector2.ZERO)
	var l := -2.82+_cut*2.93
	var h := 2.72-2.49*_cut
	stroke(l,h,r,2.3,Color("8fcfd5",a*0.86),c)
	stroke(l,lerpf(l,h,0.214),r-1,4.7,Color("ffe0bc",a),c)
	stroke(lerpf(l,h,0.15),lerpf(l,h,0.29),r-4.0,2.6,Color("fff9d8",a),c)
	stroke(lerpf(l,h,0.49),lerpf(l,h,0.68),r-2.0,4.2,Color("efaea2",a),c)
	stroke(lerpf(l,h,0.68),lerpf(l,h,0.83),r-3.0,3.1,Color("abcad1",a),c)
	draw_circle(c+Vector2(-27.0-_span*0.31,-24.0),2.6,Color("fff2ce",a),true,-1,true)
