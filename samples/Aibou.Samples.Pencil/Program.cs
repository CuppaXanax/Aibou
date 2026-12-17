using System.Collections.Immutable;
using System.Numerics;
using Aibou.Cinematics.Movie;
using Aibou.Core.Time;
using Aibou.Drawing;
using Aibou.Drawing.Software;

const int scale = 2, width = 1100, height = 820;
string output = args.Length == 0 ? Path.Combine("artifacts", "pencil") : args[0];
Directory.CreateDirectory(output);
DrawingColor paper = new(.978f, .965f, .924f);
DrawingColor graphite = new(.026f, .032f, .049f);
DrawingColor blue = new(.038f, .35f, .79f);
PencilBrush lead = new(graphite, 3.6f * scale, .85f, .48f * scale, 13 * scale, 4 * scale);
PencilBrush fine = lead with { Width = 2.1f * scale, Search = 0, Taper = 8 * scale };
PencilBrush dark = lead with { Width = 5.2f * scale, Search = 0 };
PencilBrush guide = lead with { Color = blue, Width = 2.7f * scale, Search = 6 * scale };
List<PencilStroke> marks = [];

void Line(PencilBrush brush, params float[] xy)
{
    var points = ImmutableArray.CreateBuilder<PencilPoint>(xy.Length / 2);
    for (int i = 0; i < xy.Length; i += 2)
    {
        float pressure = .77f + .19f * MathF.Sin(i * .73f + marks.Count);
        points.Add(new(new Vector2(xy[i], xy[i + 1]) * scale, pressure));
    }
    marks.Add(new(marks.Count, brush, points.MoveToImmutable()));
}

void Oval(PencilBrush brush, float cx, float cy, float rx, float ry, float tilt = 0)
{
    float[] points = new float[110];
    for (int i = 0; i < points.Length; i += 2)
    {
        float angle = i * .063f;
        Vector2 p = Vector2.Transform(new Vector2(rx * MathF.Cos(angle), ry * MathF.Sin(angle)),
            Matrix3x2.CreateRotation(tilt));
        points[i] = cx + p.X;
        points[i + 1] = cy + p.Y;
    }
    Line(brush, points);
}

void Shade(PencilBrush brush, int count, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
{
    marks.AddRange(PencilStroke.Hatch(marks.Count, brush, a * scale, b * scale, c * scale, d * scale, count, marks.Count + 73));
}

PencilLayer Layer(int id, float opacity = 1)
{
    PencilLayer layer = new(id, [.. marks], Opacity: opacity);
    marks.Clear();
    return layer;
}

// The updraft: shoulder to wrist, eye to glider, hair and scarf blown across the action.
Oval(guide, 414, 275, 157, 153, -.3f);
Oval(guide, 413, 268, 165, 145, -.5f);
Oval(guide, 371, 315, 25, 35, -.4f);
Line(guide, 454, 112, 495, 158, 530, 211, 558, 284, 569, 344, 562, 412);
Line(guide, 243, 353, 332, 322, 415, 289, 520, 248, 670, 201, 903, 131);
Line(guide, 369, 315, 411, 389, 475, 407, 565, 401, 578, 340, 595, 291, 565, 244);
Line(guide, 479, 202, 418, 334, 400, 435, 410, 551, 463, 675, 505, 839);
Oval(guide, 419, 703, 153, 223, -.36f);
Oval(guide, 452, 590, 89, 88);
Oval(guide, 672, 688, 59, 46, -.5f);
Oval(guide, 859, 430, 62, 39, -.73f);
Line(guide, 329, 596, 438, 567, 665, 693, 840, 453, 931, 367, 1004, 323);
Line(guide, 406, 604, 627, 773, 717, 741, 857, 503, 955, 428, 997, 387);
Line(guide, 47, 359, 139, 403, 287, 434, 455, 464, 572, 463);
Line(guide, 154, 613, 286, 493, 349, 433, 386, 336);
Line(guide, 625, 247, 756, 204, 998, 78, 893, 207, 749, 293);
PencilLayer construction = Layer(1, .48f);

// Hair silhouette and overlapping locks.
Line(lead, 249, 194, 288, 153, 327, 126, 376, 110, 425, 106, 460, 111, 506, 128, 531, 150, 548, 182);
Line(fine, 275, 156, 321, 123, 375, 102, 436, 102, 467, 109);
Line(lead, 450, 119, 413, 95, 369, 83, 333, 87, 309, 97, 286, 118);
Line(fine, 418, 109, 376, 93, 347, 92, 314, 103);
Line(lead, 362, 119, 328, 118, 281, 131, 244, 157, 206, 183, 164, 198, 125, 197, 91, 183);
Line(lead, 90, 182, 111, 207, 145, 221, 181, 225, 214, 220, 245, 205);
Line(fine, 214, 195, 185, 209, 150, 212, 126, 208);
Line(lead, 295, 170, 258, 195, 214, 239, 168, 267, 114, 278, 76, 273);
Line(dark, 78, 273, 111, 291, 157, 298, 208, 288, 251, 267);
Line(fine, 244, 232, 190, 270, 156, 281, 121, 283);
Line(lead, 206, 290, 166, 320, 127, 337, 87, 337, 65, 328);
Line(lead, 87, 339, 139, 353, 184, 349, 224, 332, 256, 306);
Line(lead, 235, 329, 214, 358, 178, 379, 153, 382, 186, 391, 218, 384, 255, 365);
Line(dark, 285, 298, 268, 350, 246, 383, 224, 394, 260, 390, 297, 366, 315, 348);
Line(lead, 321, 334, 302, 385, 273, 416, 310, 403, 339, 374, 346, 345);
Line(fine, 340, 384, 317, 425, 291, 435);
Line(lead, 490, 132, 534, 147, 567, 168, 601, 177, 625, 172, 607, 192, 585, 199, 560, 198, 524, 183);
Line(fine, 522, 154, 551, 178, 581, 188, 602, 187);
Line(lead, 485, 147, 500, 175, 527, 204, 558, 218, 577, 216, 559, 230, 539, 228, 505, 211, 479, 186);
Line(dark, 481, 174, 479, 212, 463, 245, 431, 274, 404, 284);
Line(lead, 462, 174, 450, 209, 425, 244, 388, 269, 354, 277, 315, 278, 354, 262, 383, 239);
Line(fine, 437, 193, 407, 229, 368, 251, 335, 257);
Line(lead, 435, 252, 417, 284, 410, 319, 421, 347, 406, 338, 391, 310, 385, 282);
Line(fine, 398, 282, 400, 310, 406, 321);
Line(lead, 388, 308, 371, 290, 354, 288, 343, 296, 341, 312, 352, 335, 371, 351, 388, 349, 396, 339);
Line(fine, 352, 315, 353, 304, 362, 302, 375, 311, 380, 322, 370, 320, 366, 328, 378, 338);
Oval(fine, 384, 348, 5, 5);
Line(fine, 384, 353, 381, 371, 372, 380, 380, 392, 387, 380, 381, 370);
Line(fine, 158, 317, 214, 296, 276, 256, 313, 215, 347, 186);
Line(fine, 196, 345, 259, 301, 291, 263, 350, 218);
Line(fine, 246, 237, 316, 173, 350, 154, 394, 141);
Line(fine, 301, 324, 331, 280, 372, 252);
Shade(fine, 24, new(219, 310), new(325, 284), new(189, 340), new(288, 368));
Shade(fine, 13, new(331, 293), new(356, 352), new(304, 367), new(325, 385));
Shade(fine, 14, new(476, 192), new(509, 212), new(456, 244), new(499, 224));

// Face plane, ear to neck and scarf.
Line(lead, 546, 226, 555, 239, 553, 249, 556, 256, 571, 270, 595, 282, 599, 287, 593, 292, 583, 298, 581, 305);
Line(fine, 564, 303, 573, 299, 579, 301);
Line(lead, 580, 303, 585, 312, 582, 318);
Line(lead, 581, 328, 586, 332, 584, 341, 579, 346, 579, 356, 576, 370, 570, 379, 557, 383, 529, 386, 490, 386, 455, 381, 423, 365);
Line(fine, 547, 348, 557, 349, 563, 346);
Line(dark, 392, 350, 390, 374, 376, 403, 354, 427);
Line(lead, 475, 382, 469, 408, 470, 424, 482, 445);
Line(fine, 420, 371, 437, 401, 451, 415);
Shade(fine, 18, new(408, 359), new(474, 384), new(379, 403), new(444, 421));
Line(lead, 305, 435, 336, 404, 362, 402, 431, 418, 487, 419, 515, 426, 526, 449, 531, 477, 518, 505, 481, 524, 419, 532, 371, 515, 331, 484, 305, 435);
Line(dark, 337, 417, 386, 443, 447, 456, 502, 450, 527, 437);
Line(fine, 353, 445, 406, 463, 459, 466, 484, 462);
Line(lead, 513, 466, 483, 482, 441, 492, 397, 491, 352, 477);
Line(fine, 496, 495, 454, 513, 415, 515, 379, 501);
Shade(fine, 22, new(379, 492), new(517, 469), new(374, 513), new(470, 522));
Line(lead, 324, 429, 304, 418, 287, 421, 268, 453, 275, 479, 292, 491, 322, 487, 344, 465);
Line(dark, 294, 429, 295, 451, 305, 467, 326, 479);
Line(lead, 283, 427, 239, 416, 171, 413, 111, 394, 56, 355, 14, 307);
Line(lead, 13, 307, 31, 378, 56, 423, 92, 460, 142, 479, 197, 480, 249, 466, 276, 472);
Line(fine, 49, 376, 90, 418, 141, 441, 208, 444, 259, 437);
Line(fine, 81, 438, 131, 461, 185, 462, 230, 453);
Line(lead, 282, 472, 236, 481, 174, 520, 116, 548, 61, 551, 21, 538, 58, 583, 106, 603, 152, 596, 203, 568, 245, 527, 291, 490);
Line(fine, 65, 567, 119, 576, 168, 561, 238, 505);
Shade(fine, 20, new(167, 523), new(270, 471), new(147, 562), new(231, 523));

// Bomber jacket and foreshortened sleeve.
Line(lead, 321, 486, 278, 514, 245, 556, 221, 617, 205, 673, 180, 719, 139, 760, 95, 788);
Line(fine, 273, 536, 241, 605, 221, 683, 194, 726);
Line(lead, 504, 510, 551, 553, 592, 582, 642, 615, 666, 618);
Line(lead, 349, 622, 344, 586, 354, 557, 376, 536, 405, 527, 438, 529, 470, 542, 498, 564, 544, 609, 596, 641, 633, 644);
Line(fine, 358, 611, 358, 578, 380, 549, 410, 541, 444, 545, 467, 556);
Line(dark, 351, 604, 373, 633, 430, 679, 488, 713, 548, 743, 582, 753, 593, 767, 616, 766, 669, 783, 705, 771, 735, 742, 754, 700, 791, 641, 827, 565, 854, 531);
Line(lead, 464, 704, 492, 755, 501, 818);
Line(fine, 382, 651, 447, 708, 464, 738, 467, 772);
Line(lead, 379, 637, 349, 689, 344, 740, 320, 789);
Line(fine, 366, 669, 312, 708, 260, 722);
Line(fine, 486, 582, 547, 649, 589, 677, 615, 683);
Line(lead, 641, 640, 608, 663, 595, 704, 598, 742, 617, 721, 649, 701);
Line(fine, 704, 697, 687, 726, 661, 739, 623, 748);
Line(dark, 621, 661, 662, 602, 707, 547, 748, 501, 760, 475);
Line(fine, 718, 580, 689, 627, 675, 678, 680, 651, 724, 610);
Line(fine, 763, 614, 737, 662, 713, 692);
Shade(fine, 25, new(395, 619), new(580, 709), new(378, 637), new(565, 749));
Shade(fine, 12, new(630, 663), new(666, 625), new(609, 723), new(622, 702));
Line(lead, 751, 486, 774, 453, 792, 430, 824, 441, 856, 469, 878, 495, 862, 532, 844, 550, 805, 534, 762, 502, 751, 486);
Line(fine, 764, 478, 798, 507, 837, 530, 855, 531);
Shade(fine, 19, new(791, 436), new(872, 497), new(760, 486), new(846, 545));

// Open hand releasing the plane.
Line(lead, 799, 437, 814, 407, 820, 379, 826, 350, 837, 326, 849, 306, 858, 302, 863, 308, 862, 321, 852, 347, 851, 368, 860, 376);
Line(lead, 850, 374, 879, 356, 905, 342, 934, 320, 957, 296, 969, 290, 976, 294, 974, 305, 956, 329, 931, 355, 902, 377);
Line(fine, 949, 319, 954, 325, 955, 332);
Line(lead, 913, 373, 949, 355, 975, 344, 1002, 326, 1015, 323, 1023, 326, 1021, 334, 1004, 349, 979, 367, 933, 392);
Line(lead, 929, 394, 963, 384, 991, 378, 1013, 366, 1025, 366, 1029, 373, 1014, 387, 990, 399, 949, 413);
Line(lead, 937, 416, 973, 411, 993, 411, 1002, 415, 996, 423, 966, 431, 931, 442, 903, 456, 881, 473, 870, 491);
Line(fine, 847, 372, 860, 392, 862, 412, 851, 436);
Line(fine, 882, 397, 900, 411, 905, 433);
Line(fine, 910, 397, 936, 393);
Line(fine, 973, 347, 979, 356, 978, 367);
Line(fine, 990, 377, 992, 387, 990, 393);
Shade(fine, 13, new(832, 444), new(891, 426), new(820, 450), new(863, 477));

// Folded paper, clear of the fingers.
Line(lead, 714, 162, 793, 140, 916, 101, 1037, 63, 971, 126, 908, 189, 863, 232, 816, 200, 783, 253, 781, 194, 714, 162);
Line(dark, 780, 195, 864, 151, 961, 103, 1037, 63);
Line(lead, 783, 251, 803, 194, 920, 125, 1037, 63);
Line(fine, 800, 191, 832, 209);
Shade(fine, 22, new(783, 195), new(973, 96), new(784, 246), new(967, 103));
Line(fine, 635, 207, 682, 188, 724, 175);
Line(fine, 637, 285, 704, 257, 749, 235);
Line(fine, 697, 281, 728, 266, 747, 255);
Line(fine, 305, 586, 324, 553, 349, 532, 375, 522);
Line(lead, 305, 650, 291, 681, 272, 700, 243, 712);
Line(fine, 320, 633, 296, 675, 271, 695);
Line(fine, 392, 676, 381, 720, 385, 749, 405, 788);
Line(fine, 364, 719, 356, 749, 361, 777);
Line(fine, 362, 660, 327, 677, 291, 702, 264, 745, 251, 793);
Shade(fine, 14, new(368, 661), new(436, 696), new(325, 694), new(405, 713));
Line(lead, 492, 606, 476, 621, 452, 633, 419, 635, 403, 621, 399, 595, 408, 574, 425, 565, 448, 565, 471, 576, 492, 606);
Line(fine, 480, 606, 461, 621, 435, 628, 417, 623, 407, 604, 412, 583, 430, 571, 453, 574, 471, 589, 480, 606);
Line(lead, 416, 604, 465, 586, 445, 616, 440, 601, 416, 604);
Line(fine, 440, 601, 465, 586);
Line(fine, 156, 390, 195, 403, 224, 401, 258, 387);
Line(fine, 123, 240, 153, 246, 192, 238, 247, 210);
Line(fine, 73, 289, 47, 276, 34, 255, 39, 244, 54, 245, 67, 251);
Line(fine, 321, 160, 364, 140, 401, 131, 435, 134, 461, 148);
Line(fine, 275, 129, 311, 92, 345, 75, 381, 69, 413, 74, 441, 88);
Line(fine, 167, 172, 197, 159, 230, 133, 259, 119, 293, 114);
Line(fine, 116, 360, 148, 367, 193, 358);
Line(fine, 298, 487, 283, 510, 223, 570, 171, 606, 144, 615);
Line(fine, 187, 496, 133, 504, 75, 489, 45, 469);
Line(fine, 717, 108, 845, 79, 945, 51);
Line(fine, 745, 120, 820, 97);
PencilLayer body = Layer(2);

Line(lead, 471, 257, 487, 244, 507, 247, 530, 257);
Line(dark, 475, 272, 492, 265, 513, 268, 531, 279);
Line(fine, 497, 286, 512, 291, 528, 287);
Oval(dark, 506, 279, 8, 10);
Line(lead, 539, 333, 559, 328, 583, 320);
PencilLayer face = Layer(3);
PencilLayer draft = face;
Line(fine with { Erase = true, Width = 74 * scale, Grain = 0, Taper = 0 }, 475, 269, 527, 270, 476, 269);
Line(fine with { Erase = true, Width = 34 * scale, Grain = 0, Taper = 0 }, 537, 332, 585, 322, 537, 332);
Line(lead, 465, 244, 482, 233, 506, 227, 523, 229);
Line(fine, 466, 248, 497, 233, 524, 231);
Line(dark, 460, 267, 477, 268, 495, 253, 513, 247, 525, 248, 536, 255);
Line(lead, 468, 269, 487, 258, 510, 250, 532, 252);
Line(fine, 474, 265, 466, 259, 463, 253);
Line(fine, 477, 257, 500, 243, 515, 241);
Line(fine, 487, 282, 500, 287, 516, 285, 531, 274);
Line(lead, 501, 253, 500, 263, 505, 275, 514, 280, 523, 276, 528, 263, 524, 250);
Line(dark, 510, 252, 508, 261, 511, 270, 517, 273, 523, 266, 523, 252);
Shade(dark, 6, new(504, 252), new(525, 249), new(510, 261), new(524, 266));
Line(fine with { Color = paper, Width = 6 * scale, Taper = 0, Grain = 0 }, 509, 257, 512, 259, 509, 257);
Line(lead, 530, 317, 542, 323, 558, 325, 582, 318);
Line(fine, 537, 322, 554, 333, 566, 333, 581, 327, 584, 320);
Line(dark, 545, 325, 559, 328, 581, 320);
Shade(fine, 6, new(463, 299), new(504, 291), new(451, 318), new(495, 306));
face = face with { Strokes = face.Strokes.AddRange(marks.Select(m => m with { Id = m.Id + 100 })) };
marks.Clear();

PencilSheet Prepare(PencilLayer features, bool guides) =>
    new(width * scale, height * scale, new FrameRate(24), [new(42, [construction with { Visible = guides }, body, features])],
        [new(0, 8, 42), new(12, 14, 42)]);
using SoftwareDrawingImage target = new(width * scale, height * scale);
using SoftwareDrawingImage scratch = new(target.Width, target.Height);
using SoftwareDrawingImage preview = new(width, height);
SoftwareLanczos filter = new(target.Width, target.Height, width, height);
void Export(PencilSheet sheet, string name)
{
    sheet.Render(0, target, scratch, paper);
    filter.Downsample(target, preview);
    float[] pixels = Array.ConvertAll(preview.Buffer.ToArray(), b => b / 255f);
    using FileStream png = File.Create(Path.Combine(output, $"{name}.png"));
    MovieImageWriter.WritePng(png, pixels, width, height);
    Console.WriteLine($"{name}: {png.Length} bytes");
}

Export(Prepare(draft, true), "before");
PencilSheet final = Prepare(face, true);
string file = Path.Combine(output, "updraft.pcl");
using (FileStream save = File.Create(file))
{
    final.Save(save);
}
using (FileStream load = File.OpenRead(file))
{
    PencilSheet replay = PencilSheet.Load(load);
    Export(replay, "after");
    final.Render(13, scratch, target, paper);
    // Compare at delivery resolution after reusing the two raster buffers.
    using SoftwareDrawingImage held = new(width, height);
    filter.Downsample(scratch, held);
    if (!held.Buffer.Span.SequenceEqual(preview.Buffer.Span) || !ReferenceEquals(replay.At(0), replay.At(12)))
    {
        throw new InvalidDataException("Pencil replay mismatch.");
    }
}
Export(Prepare(face, false), "graphite");
Export(new(target.Width, target.Height, final.Rate, [new(42, [construction with { Opacity = 1 }])], final.Exposures), "construction");

for (int i = 0; i < 4; i++)
{
    PencilBrush test = lead with { Width = (9 + i * 2) * scale, Search = 0, Grain = i / 3f, Taper = 45 * scale };
    float y = 80 + i * 83;
    marks.Add(new(i, test, [new(new Vector2(70, y) * scale, .1f), new(new Vector2(330, y - 22) * scale, .55f),
        new(new Vector2(761, y + 12) * scale), new(new Vector2(1030, y - 12) * scale, .75f)]));
}
for (int i = 0; i < 3; i++)
{
    float y = 422 + i * 51;
    Line(lead with { Jitter = i * scale, Search = 8 * i * scale, Width = 6 * scale },
        70, y, 205, y - 21, 382, y - 14, 660, y + 15, 840, y + 11, 1030, y - 13);
}
for (int i = 0; i < 4; i++)
{
    int x = 67 + i * 248;
    Shade(i == 0 ? guide : lead, 18 + i * 9, new(x + 65, 607), new(x + 228, 607), new(x, 755), new(x + 163, 755));
    if (i >= 2)
    {
        Shade(fine, 28, new(x + 40, 654), new(x + 199, 654), new(x + 76, 755), new(x + 226, 755));
    }
}
Export(new(target.Width, target.Height, final.Rate, [new(42, [Layer(4)])], final.Exposures), "brushes");
