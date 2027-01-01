# Notices

## MapleRay-LensGenerator

Three ideas in ShaferRefine come from MapleRay-LensGenerator by Xiangjiang Bao
(https://github.com/XekBao/MapleRay-LensGenerator, MIT License, Copyright (c) 2026 Xiangjiang Bao):

- a compact native lens evaluator, with no heap allocation while it traces, driven from a managed program;
- solving the last surface's curvature for the focal length at every step of the optimization, instead of scaling
  the lens afterwards;
- short trial optimizations of a shortlist of starts before the full ones (`--trials`, off by default).

The ShaferRefine kernel is written anew for Shafer's surface rules. If code from MapleRay-LensGenerator is ever
copied here, its MIT notice must be kept with it:

> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
> documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
> rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
> persons to whom the Software is furnished to do so, subject to the following conditions: The above copyright notice
> and this permission notice shall be included in all copies or substantial portions of the Software.

## AberrationCalculator

`external/AberrationCalculator` is a copy of AberrationCalculator by Javier A Ruiz (MIT).

## Method

D. Shafer, "Simple method for designing lenses," Proc. SPIE 237, 1980 International Lens Design Conference. Cited,
not included.
