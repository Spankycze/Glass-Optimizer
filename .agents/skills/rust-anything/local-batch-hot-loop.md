## 2b. Batch a hot loop

For a function called over many items (search, scoring, formatting a list):

```sh
rust-anything bridge <repo> <unit> --batch fn:param    # or: rust-anything refresh <crate> --batch fn:param
```

This generates a class that takes the `param` values once and keeps them in Rust:
`new FnBatch(items)` (TS, Python, Java), `Mod::FnBatch.new(items)` (Ruby), `NewFnBatch(items)`
(Go). Per query, `run(<other args>)` returns every result as one array, and `rank(<other args>,
min)` returns the item indexes, best first. It runs on all cores, and errors are the original's.
Close the batch when done in Go and Java (finalizers are only a fallback).

- Make the caller build the batch once, not per query. Map returned indexes back to items with a
  plain loop; in JS, `Array.from(order, fn)` costs 20x more.
- To prepare items once (lowercase, masks, position tables), define `pub struct FnIndex` in
  `port.rs` with `new(items)` and `run(<other args>) -> Result<Vec<R>, String>`. It must give the
  same result as the function, item by item: test it against the function over every item.
- When ranking can skip work, give the index its own `rank(<other args>, min) -> Result<Vec<u32>,
  String>` (narrowing to the last query's matches as the user types, table lookups). It must
  match ranking the function's results: score high to low, ties in item order.
- A batch multiplies the port's per-item speed by the cores. Against compiled originals (Go,
  Java) the port itself must be fast: handle ASCII without Unicode tables, build each result in one
  pre-sized `String`, avoid intermediate copies. Keep `diff` passing.
- Items and other arguments: numbers, booleans and strings (Ruby: any value); results: numbers,
  booleans or strings. Not for C.
- Batch crates allocate with mimalloc, which is built from C. Pass `--allocator rusty_alloc` to
  `bridge` if the target has no C compiler.

