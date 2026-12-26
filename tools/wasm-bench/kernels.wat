;; Two pieces of what a bot computes, scalar, in the same order of operations as Program.cs.
(module
  (memory (export "memory") 8)
  ;; A layer of a network: out[j] = squash(sum p[w + i] * in[i] + p[b + j]); addresses in bytes; last: no squash.
  (func $layer (param $in i32) (param $nin i32) (param $out i32) (param $nout i32) (param $w i32) (param $last i32)
    (local $j i32) (local $i i32) (local $b i32) (local $z f32) (local $q f32)
    (local.set $b (i32.add (local.get $w) (i32.shl (i32.mul (local.get $nin) (local.get $nout)) (i32.const 2))))
    (block $done (loop $rows
      (br_if $done (i32.ge_s (local.get $j) (local.get $nout)))
      (local.set $z (f32.const 0)) (local.set $i (i32.const 0))
      (block $end (loop $sum
        (br_if $end (i32.ge_s (local.get $i) (local.get $nin)))
        (local.set $z (f32.add (local.get $z) (f32.mul
          (f32.load (i32.add (local.get $w) (i32.shl (local.get $i) (i32.const 2))))
          (f32.load (i32.add (local.get $in) (i32.shl (local.get $i) (i32.const 2)))))))
        (local.set $i (i32.add (local.get $i) (i32.const 1)))
        (br $sum)))
      (local.set $w (i32.add (local.get $w) (i32.shl (local.get $nin) (i32.const 2))))
      (local.set $z (f32.add (local.get $z) (f32.load (i32.add (local.get $b) (i32.shl (local.get $j) (i32.const 2))))))
      (if (i32.eqz (local.get $last)) (then
        (local.set $z (f32.max (f32.const -3) (f32.min (f32.const 3) (local.get $z))))
        (local.set $q (f32.mul (local.get $z) (local.get $z)))
        (local.set $z (f32.div (f32.mul (local.get $z) (f32.add (f32.const 27) (local.get $q)))
                               (f32.add (f32.const 27) (f32.mul (f32.const 9) (local.get $q)))))))
      (f32.store (i32.add (local.get $out) (i32.shl (local.get $j) (i32.const 2))) (local.get $z))
      (local.set $j (i32.add (local.get $j) (i32.const 1)))
      (br $rows))))
  ;; 343-128-128-12. Inputs at 1024, then the layers' outputs at 4096, 8192, 12288; parameters from 65536.
  (func (export "network")
    (call $layer (i32.const 1024) (i32.const 343) (i32.const 4096) (i32.const 128) (i32.const 65536) (i32.const 0))
    (call $layer (i32.const 4096) (i32.const 128) (i32.const 8192) (i32.const 128) (i32.const 241664) (i32.const 0))
    (call $layer (i32.const 8192) (i32.const 128) (i32.const 12288) (i32.const 12) (i32.const 307712) (i32.const 1)))
  ;; Is the pixel in a solid tile of 10 px? 32 x 24 bytes at 0, borders wrap.
  (func $solid (param $x i32) (param $y i32) (result i32)
    (i32.load8_u (i32.add
      (i32.mul (i32.div_s (i32.rem_s (i32.add (local.get $y) (i32.const 24000)) (i32.const 240)) (i32.const 10)) (i32.const 32))
      (i32.div_s (i32.rem_s (i32.add (local.get $x) (i32.const 32000)) (i32.const 320)) (i32.const 10)))))
  ;; Bodies that run, fall and jump on the tiles, a few choices each, as a search does: branches, integers, small calls.
  (func (export "search") (param $bodies i32) (param $steps i32) (result i32)
    (local $n i32) (local $t i32) (local $r i32) (local $x i32) (local $y i32) (local $vy i32) (local $dir i32) (local $sum i32) (local $k i32)
    (local.set $r (i32.const 12345))
    (block $done (loop $each
      (br_if $done (i32.ge_s (local.get $n) (local.get $bodies)))
      (local.set $r (i32.add (i32.mul (local.get $r) (i32.const 1103515245)) (i32.const 12345)))
      (local.set $x (i32.rem_u (i32.shr_u (local.get $r) (i32.const 8)) (i32.const 320)))
      (local.set $y (i32.rem_u (i32.shr_u (local.get $r) (i32.const 16)) (i32.const 240)))
      (local.set $dir (i32.sub (i32.and (i32.shr_u (local.get $r) (i32.const 28)) (i32.const 2)) (i32.const 1)))
      (local.set $vy (i32.const 0)) (local.set $t (i32.const 0))
      (block $end (loop $step
        (br_if $end (i32.ge_s (local.get $t) (local.get $steps)))
        (if (call $solid (i32.add (local.get $x) (i32.mul (local.get $dir) (i32.const 5))) (local.get $y))
          (then (local.set $dir (i32.sub (i32.const 0) (local.get $dir))))
          (else (local.set $x (i32.add (local.get $x) (local.get $dir)))))
        (if (call $solid (local.get $x) (i32.add (local.get $y) (i32.const 8)))
          (then
            (local.set $vy (i32.const 0))
            (local.set $r (i32.add (i32.mul (local.get $r) (i32.const 1103515245)) (i32.const 12345)))
            (if (i32.lt_u (i32.and (i32.shr_u (local.get $r) (i32.const 16)) (i32.const 15)) (i32.const 2))
              (then (local.set $vy (i32.const -4)) (local.set $y (i32.sub (local.get $y) (i32.const 2))))))
          (else
            (if (i32.and (local.get $t) (i32.const 1)) (then
              (if (i32.lt_s (local.get $vy) (i32.const 3)) (then (local.set $vy (i32.add (local.get $vy) (i32.const 1)))))))
            (local.set $k (i32.const 0))
            (block $stop (loop $fall
              (br_if $stop (i32.ge_s (local.get $k) (select (local.get $vy) (i32.sub (i32.const 0) (local.get $vy)) (i32.gt_s (local.get $vy) (i32.const 0)))))
              (br_if $stop (call $solid (local.get $x) (i32.add (local.get $y) (select (i32.const 8) (i32.const -8) (i32.gt_s (local.get $vy) (i32.const 0))))))
              (local.set $y (i32.add (local.get $y) (select (i32.const 1) (i32.const -1) (i32.gt_s (local.get $vy) (i32.const 0)))))
              (local.set $k (i32.add (local.get $k) (i32.const 1)))
              (br $fall)))))
        (local.set $t (i32.add (local.get $t) (i32.const 1)))
        (br $step)))
      (local.set $sum (i32.xor (i32.mul (local.get $sum) (i32.const 31)) (i32.add (i32.mul (local.get $x) (i32.const 1000)) (local.get $y))))
      (local.set $n (i32.add (local.get $n) (i32.const 1)))
      (br $each)))
    (local.get $sum)))
