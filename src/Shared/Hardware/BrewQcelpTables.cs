namespace Core.Games.ClassicBrew;

/// <summary>
/// QCELP-13K's tables, as 3GPP2 C.S0020-A v1.0 prints them (TIA/EIA IS-733's text, read from ARIB STD-T64-C.S0020-A
/// v1.0, 2004): each named by its table. The VQ and codebook values are kept as the decimals the tables print, in
/// integer units, and quantized where they are read, by the rule each table names; read by a script from the
/// document's text and checked against its bit counts (Table 2.4.1-2).
/// </summary>
static class BrewQcelpTables
{
    /// <summary>Table 2.4.3.2.6.3-1, LSPVQ1: 64 pairs (the two LSP differences), in units of 0.0001. Its row 43 is printed "48" in the table; it stands between 42 and 44 there.</summary>
    public static readonly short[] LspVq1 =
    [
        327, 118, 919, 111, 427, 440, 1327, 185, 469, 50, 1272, 91, 892, 59, 1771, 193,
        222, 158, 1100, 127, 827, 55, 978, 791, 665, 47, 700, 1401, 670, 859, 1913, 1048,
        471, 215, 1046, 125, 645, 298, 1599, 160, 593, 39, 1187, 462, 749, 341, 1520, 511,
        290, 792, 909, 362, 753, 81, 1111, 1058, 519, 253, 828, 839, 685, 541, 1421, 1258,
        386, 130, 962, 119, 542, 387, 1431, 185, 526, 51, 1175, 260, 831, 167, 1728, 510,
        273, 437, 1172, 113, 771, 144, 1122, 751, 619, 119, 492, 1276, 658, 695, 1882, 615,
        415, 200, 1018, 88, 681, 339, 1436, 325, 555, 122, 1042, 485, 826, 345, 1374, 743,
        383, 1018, 1005, 358, 704, 86, 1301, 586, 597, 241, 832, 621, 555, 573, 1504, 839,
    ];

    /// <summary>Table 2.4.3.2.6.3-2, LSPVQ2: 128 pairs (the two LSP differences), in units of 0.0001.</summary>
    public static readonly short[] LspVq2 =
    [
        255, 293, 904, 219, 151, 1211, 1447, 498, 470, 253, 1559, 177, 1547, 994, 2394, 242,
        91, 813, 857, 590, 934, 1326, 1889, 282, 813, 472, 1057, 1494, 450, 3315, 2163, 1895,
        538, 532, 1399, 218, 146, 1552, 1755, 626, 822, 202, 1299, 663, 706, 1732, 2656, 401,
        418, 745, 762, 1038, 583, 1748, 1746, 1285, 527, 1169, 1314, 830, 556, 2116, 1073, 2321,
        297, 570, 981, 403, 468, 1103, 1740, 243, 725, 179, 1255, 474, 1374, 1362, 1922, 912,
        285, 947, 930, 700, 593, 1372, 1909, 576, 588, 916, 1110, 1116, 224, 2719, 1633, 2220,
        402, 520, 1061, 448, 402, 1352, 1499, 775, 664, 589, 1081, 727, 801, 2206, 2165, 1157,
        566, 802, 911, 1116, 306, 1703, 1792, 836, 655, 999, 1061, 1038, 298, 2089, 1110, 1753,
        361, 311, 970, 239, 265, 1231, 1495, 573, 566, 262, 1569, 293, 1341, 1144, 2271, 544,
        214, 877, 847, 719, 794, 1384, 2067, 274, 703, 688, 1099, 1306, 391, 2947, 2024, 1670,
        471, 525, 1245, 290, 264, 1557, 1568, 807, 718, 399, 1193, 685, 883, 1594, 2729, 764,
        500, 754, 809, 1108, 541, 1648, 1523, 1385, 614, 1196, 1209, 847, 345, 2242, 1442, 1747,
        199, 560, 1092, 194, 349, 1253, 1653, 507, 625, 354, 1376, 431, 1187, 1465, 2164, 872,
        360, 974, 1008, 698, 704, 1346, 2114, 452, 720, 816, 1240, 1089, 439, 2475, 1498, 2040,
        336, 718, 1213, 187, 451, 1450, 1368, 885, 592, 578, 1131, 531, 861, 1855, 1764, 1500,
        444, 970, 935, 903, 424, 1687, 1633, 1102, 793, 897, 1060, 897, 185, 2011, 1205, 1855,
    ];

    /// <summary>Table 2.4.3.2.6.3-3, LSPVQ3: 128 pairs (the two LSP differences), in units of 0.0001.</summary>
    public static readonly short[] LspVq3 =
    [
        255, 283, 1296, 355, 543, 343, 2073, 274, 204, 1099, 1562, 523, 1388, 161, 2784, 274,
        112, 849, 1870, 175, 1189, 160, 1490, 1088, 969, 1115, 659, 3322, 1158, 1073, 3183, 1363,
        517, 223, 1740, 223, 704, 387, 2637, 234, 692, 1005, 1287, 1610, 952, 532, 2393, 646,
        490, 552, 1619, 657, 845, 670, 1784, 2280, 191, 1775, 272, 2868, 942, 952, 2628, 1479,
        278, 579, 1565, 218, 814, 180, 2379, 187, 276, 1444, 1199, 1223, 1200, 349, 3009, 307,
        312, 844, 1898, 306, 863, 470, 1685, 1241, 513, 1727, 711, 2233, 1085, 864, 3398, 527,
        414, 440, 1356, 612, 964, 147, 2173, 738, 465, 1292, 877, 1749, 1104, 689, 2105, 1311,
        580, 864, 1895, 752, 652, 609, 1485, 1699, 514, 1400, 386, 2131, 933, 798, 2473, 986,
        334, 360, 1375, 398, 621, 276, 2183, 280, 311, 1114, 1382, 807, 1284, 175, 2605, 636,
        230, 816, 1739, 408, 1074, 176, 1619, 1120, 784, 1371, 448, 3050, 1189, 880, 3039, 1165,
        424, 241, 1672, 186, 815, 333, 2432, 324, 584, 1029, 1137, 1546, 1015, 585, 2198, 995,
        574, 581, 1746, 647, 733, 740, 1938, 1737, 347, 1710, 373, 2429, 787, 1061, 2439, 1438,
        185, 536, 1489, 178, 703, 216, 2178, 482, 154, 1421, 1414, 994, 1103, 352, 3072, 473,
        408, 819, 2055, 168, 998, 354, 1917, 1140, 665, 1799, 993, 2213, 1234, 631, 3003, 762,
        373, 620, 1518, 425, 913, 300, 1966, 836, 402, 1185, 948, 1385, 1121, 555, 1802, 1509,
        474, 886, 1888, 610, 739, 585, 1231, 2379, 661, 1335, 205, 2211, 823, 822, 2480, 1179,
    ];

    /// <summary>Table 2.4.3.2.6.3-4, LSPVQ4: 64 pairs (the two LSP differences), in units of 0.0001.</summary>
    public static readonly short[] LspVq4 =
    [
        348, 311, 812, 1145, 552, 461, 1826, 263, 601, 675, 1730, 172, 1523, 193, 2449, 277,
        334, 668, 805, 1441, 1319, 207, 1684, 910, 582, 1318, 1403, 1098, 979, 832, 2700, 1359,
        624, 228, 1292, 979, 800, 195, 2226, 285, 730, 862, 1537, 601, 1115, 509, 2720, 354,
        218, 1167, 1212, 1538, 1074, 247, 1674, 1710, 322, 2142, 1263, 777, 981, 556, 2119, 1710,
        193, 596, 1035, 957, 694, 397, 1997, 253, 743, 603, 1584, 321, 1346, 346, 2221, 708,
        451, 732, 1040, 1415, 1184, 230, 1853, 919, 310, 1661, 1625, 706, 856, 843, 2902, 702,
        467, 348, 1108, 1048, 859, 306, 1964, 463, 560, 1013, 1425, 533, 1142, 634, 2391, 879,
        397, 1084, 1345, 1700, 976, 248, 1887, 1189, 644, 2087, 1262, 603, 877, 550, 2203, 1307,
    ];

    /// <summary>Table 2.4.3.2.6.3-5, LSPVQ5: 64 pairs (the two LSP differences), in units of 0.0001.</summary>
    public static readonly short[] LspVq5 =
    [
        360, 222, 820, 1097, 601, 319, 1656, 198, 604, 513, 1552, 141, 1391, 155, 2474, 261,
        269, 785, 1463, 646, 1123, 191, 2015, 223, 785, 844, 1202, 1011, 980, 807, 3014, 793,
        570, 180, 1135, 1382, 778, 256, 1901, 179, 807, 622, 1461, 458, 1231, 178, 2028, 821,
        387, 927, 1496, 1004, 888, 392, 2246, 341, 295, 1462, 1156, 694, 1022, 473, 2226, 1364,
        210, 478, 1029, 1020, 722, 181, 1730, 251, 730, 488, 1465, 293, 1303, 326, 2595, 387,
        458, 584, 1569, 742, 1029, 173, 1910, 495, 605, 1159, 1268, 719, 973, 646, 2872, 428,
        443, 334, 835, 1465, 912, 138, 1716, 442, 620, 778, 1316, 450, 1186, 335, 1446, 1665,
        486, 1050, 1675, 1019, 880, 278, 2214, 202, 539, 1564, 1142, 533, 984, 391, 2130, 1089,
    ];

    /// <summary>Table 2.4.6.1-1, the circular codebook for Rate 1/2 frames: 128 values in units of 0.01.</summary>
    public static readonly short[] HalfCodebook =
    [
        0, -200, 0, -150, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, -150, -100, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 250,
        0, 0, 0, 0, 0, 0, 200, 0, 0, 150, 100, 0, 150, 200, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 150, 0, 0,
        -150, 150, 0, 0, -100, 0, 150, 0, 0, 0, 0, 0, 0, 0, -250, 0,
        0, 0, 0, 150, 0, 0, 0, 150, 0, 0, 0, 0, 0, 0, 0, 200,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 150, 300, -150, -200, 0, -150, -150,
        150, -150, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
    ];

    /// <summary>Table 2.4.6.1-2, the circular codebook for Rate 1 frames: 128 values in units of 0.01.</summary>
    public static readonly short[] FullCodebook =
    [
        10, -65, -59, 12, 110, 34, -134, 157, 104, -84, -34, -115, 23, -101, 3, 45,
        -101, -16, -59, 28, -45, 134, -67, 22, 61, -29, 226, -26, -55, -179, 157, -51,
        -220, -93, -37, 60, 118, 74, -48, -95, -181, 111, 36, -52, -215, 78, -112, 39,
        -17, -47, -223, 19, 12, -98, -142, 130, 54, -127, 21, -12, 39, -48, 12, 128,
        6, -167, 82, -102, -79, 55, -44, 48, -20, -53, 8, -61, 11, -70, -157, -168,
        20, -56, -74, 78, 33, -63, -173, -2, -75, -53, -146, 77, 66, -29, 9, -75,
        65, 119, -43, 76, 233, 98, 125, -156, -27, 78, -9, 170, 176, 143, -148, -7,
        27, -136, 5, 27, 18, 139, 204, 7, -184, -197, 52, -3, 78, -189, 8, -65,
    ];

    /// <summary>Table 2.4.6.2.1-3, Ĝ1 (0 to 60 dB) to the linear gain Ĝa, in eighths (the table's three fractional
    /// bits).</summary>
    public static readonly short[] GainEighths =
    [
        8, 9, 10, 11, 13, 14, 16, 18, 20, 23, 25, 28, 32, 36, 40, 45,
        50, 57, 64, 71, 80, 90, 101, 113, 127, 142, 160, 179, 201, 225, 253, 284,
        318, 357, 401, 450, 505, 566, 635, 713, 800, 898, 1007, 1130, 1268, 1423, 1596, 1791,
        2010, 2255, 2530, 2839, 3185, 3573, 4009, 4499, 5048, 5664, 6355, 7130, 8000,
    ];

    /// <summary>Table 2.4.8.1.2-1, the band-pass filter of Rate 1/4's white excitation, h(1) to h(21).</summary>
    public static readonly double[] RandomBandPass =
    [
        -0.1344519, 0.01735384, -0.06905826, 0.02434368, -0.08210701, 0.03041388,
        -0.09251384, 0.03501983, -0.09918777, 0.03749518, 0.8985137, 0.03749518,
        -0.09918777, 0.03501983, -0.09251384, 0.03041388, -0.08210701, 0.02434368,
        -0.06905826, 0.01735384, -0.1344519,
    ];

    /// <summary>Table 2.4.7.1-1, the Rate 1 packet: bits 265 to 0, first sent first, each code and its bit as the table names it (CINDEX is CBINDEX).</summary>
    public const string PackingRate1 =
        "LSPV3[2] LSPV3[1] LSPV3[0] LSPV2[6] LSPV2[5] LSPV2[4] LSPV2[3] LSPV2[2] LSPV2[1] LSPV2[0] LSPV1[5] LSPV1[4] " +
        "LSPV1[3] LSPV1[2] LSPV1[1] LSPV1[0] LSPV5[5] LSPV5[4] LSPV5[3] LSPV5[2] LSPV5[1] LSPV5[0] LSPV4[5] LSPV4[4] " +
        "LSPV4[3] LSPV4[2] LSPV4[1] LSPV4[0] LSPV3[6] LSPV3[5] LSPV3[4] LSPV3[3] CBSIGN1[0] CBGAIN1[3] CBGAIN1[2] CBGAIN1[1] " +
        "CBGAIN1[0] PFRAC1[0] PLAG1[6] PLAG1[5] PLAG1[4] PLAG1[3] PLAG1[2] PLAG1[1] PLAG1[0] PGAIN1[2] PGAIN1[1] PGAIN1[0] " +
        "CINDEX2[3] CINDEX2[2] CINDEX2[1] CINDEX2[0] CBSIGN2[0] CBGAIN2[3] CBGAIN2[2] CBGAIN2[1] CBGAIN2[0] CINDEX1[6] CINDEX1[5] CINDEX1[4] " +
        "CINDEX1[3] CINDEX1[2] CINDEX1[1] CINDEX1[0] CBGAIN4[0] CINDEX3[6] CINDEX3[5] CINDEX3[4] CINDEX3[3] CINDEX3[2] CINDEX3[1] CINDEX3[0] " +
        "CBSIGN3[0] CBGAIN3[3] CBGAIN3[2] CBGAIN3[1] CBGAIN3[0] CINDEX2[6] CINDEX2[5] CINDEX2[4] PLAG2[2] PLAG2[1] PLAG2[0] PGAIN2[2] " +
        "PGAIN2[1] PGAIN2[0] CINDEX4[6] CINDEX4[5] CINDEX4[4] CINDEX4[3] CINDEX4[2] CINDEX4[1] CINDEX4[0] CBSIGN4[0] CBGAIN4[2] CBGAIN4[1] " +
        "CINDEX5[5] CINDEX5[4] CINDEX5[3] CINDEX5[2] CINDEX5[1] CINDEX5[0] CBSIGN5[0] CBGAIN5[3] CBGAIN5[2] CBGAIN5[1] CBGAIN5[0] PFRAC2[0] " +
        "PLAG2[6] PLAG2[5] PLAG2[4] PLAG2[3] CBGAIN7[2] CBGAIN7[1] CBGAIN7[0] CINDEX6[6] CINDEX6[5] CINDEX6[4] CINDEX6[3] CINDEX6[2] " +
        "CINDEX6[1] CINDEX6[0] CBSIGN6[0] CBGAIN6[3] CBGAIN6[2] CBGAIN6[1] CBGAIN6[0] CINDEX5[6] CINDEX8[2] CINDEX8[1] CINDEX8[0] CBSIGN8[0] " +
        "CBGAIN8[2] CBGAIN8[1] CBGAIN8[0] CINDEX7[6] CINDEX7[5] CINDEX7[4] CINDEX7[3] CINDEX7[2] CINDEX7[1] CINDEX7[0] CBSIGN7[0] CBGAIN7[3] " +
        "CBGAIN9[0] PFRAC3[0] PLAG3[6] PLAG3[5] PLAG3[4] PLAG3[3] PLAG3[2] PLAG3[1] PLAG3[0] PGAIN3[2] PGAIN3[1] PGAIN3[0] " +
        "CINDEX8[6] CINDEX8[5] CINDEX8[4] CINDEX8[3] CBSIGN10[0] CBGAIN10[3] CBGAIN10[2] CBGAIN10[1] CBGAIN10[0] CINDEX9[6] CINDEX9[5] CINDEX9[4] " +
        "CINDEX9[3] CINDEX9[2] CINDEX9[1] CINDEX9[0] CBSIGN9[0] CBGAIN9[3] CBGAIN9[2] CBGAIN9[1] CINDEX11[3] CINDEX11[2] CINDEX11[1] CINDEX11[0] " +
        "CBSIGN11[0] CBGAIN11[3] CBGAIN11[2] CBGAIN11[1] CBGAIN11[0] CINDEX10[6] CINDEX10[5] CINDEX10[4] CINDEX10[3] CINDEX10[2] CINDEX10[1] CINDEX10[0] " +
        "PGAIN4[1] PGAIN4[0] CINDEX12[6] CINDEX12[5] CINDEX12[4] CINDEX12[3] CINDEX12[2] CINDEX12[1] CINDEX12[0] CBSIGN12[0] CBGAIN12[2] CBGAIN12[1] " +
        "CBGAIN12[0] CINDEX11[6] CINDEX11[5] CINDEX11[4] CINDEX13[1] CINDEX13[0] CBSIGN13[0] CBGAIN13[3] CBGAIN13[2] CBGAIN13[1] CBGAIN13[0] PFRAC4[0] " +
        "PLAG4[6] PLAG4[5] PLAG4[4] PLAG4[3] PLAG4[2] PLAG4[1] PLAG4[0] PGAIN4[2] CINDEX14[5] CINDEX14[4] CINDEX14[3] CINDEX14[2] " +
        "CINDEX14[1] CINDEX14[0] CBSIGN14[0] CBGAIN14[3] CBGAIN14[2] CBGAIN14[1] CBGAIN14[0] CINDEX13[6] CINDEX13[5] CINDEX13[4] CINDEX13[3] CINDEX13[2] " +
        "CBGAIN16[2] CBGAIN16[1] CBGAIN16[0] CINDEX15[6] CINDEX15[5] CINDEX15[4] CINDEX15[3] CINDEX15[2] CINDEX15[1] CINDEX15[0] CBSIGN15[0] CBGAIN15[3] " +
        "CBGAIN15[2] CBGAIN15[1] CBGAIN15[0] CINDEX14[6] RESERVED RESERVED CINDEX16[6] CINDEX16[5] CINDEX16[4] CINDEX16[3] CINDEX16[2] CINDEX16[1] " +
        "CINDEX16[0] CBSIGN16[0]";

    /// <summary>Table 2.4.7.2-1, the Rate 1/2 packet: bits 123 to 0, first sent first, each code and its bit as the table names it (CINDEX is CBINDEX).</summary>
    public const string PackingRate2 =
        "LSPV3[2] LSPV3[1] LSPV3[0] LSPV2[6] LSPV2[5] LSPV2[4] LSPV2[3] LSPV2[2] LSPV2[1] LSPV2[0] LSPV1[5] LSPV1[4] " +
        "LSPV1[3] LSPV1[2] LSPV1[1] LSPV1[0] LSPV5[5] LSPV5[4] LSPV5[3] LSPV5[2] LSPV5[1] LSPV5[0] LSPV4[5] LSPV4[4] " +
        "LSPV4[3] LSPV4[2] LSPV4[1] LSPV4[0] LSPV3[6] LSPV3[5] LSPV3[4] LSPV3[3] CBSIGN1[0] CBGAIN1[3] CBGAIN1[2] CBGAIN1[1] " +
        "CBGAIN1[0] PFRAC1[0] PLAG1[6] PLAG1[5] PLAG1[4] PLAG1[3] PLAG1[2] PLAG1[1] PLAG1[0] PGAIN1[2] PGAIN1[1] PGAIN1[0] " +
        "PLAG2[5] PLAG2[4] PLAG2[3] PLAG2[2] PLAG2[1] PLAG2[0] PGAIN2[2] PGAIN2[1] PGAIN2[0] CINDEX1[6] CINDEX1[5] CINDEX1[4] " +
        "CINDEX1[3] CINDEX1[2] CINDEX1[1] CINDEX1[0] PGAIN3[1] PGAIN3[0] CINDEX2[6] CINDEX2[5] CINDEX2[4] CINDEX2[3] CINDEX2[2] CINDEX2[1] " +
        "CINDEX2[0] CBSIGN2[0] CBGAIN2[3] CBGAIN2[2] CBGAIN2[1] CBGAIN2[0] PFRAC2[0] PLAG2[6] CINDEX3[1] CINDEX3[0] CBSIGN3[0] CBGAIN3[3] " +
        "CBGAIN3[2] CBGAIN3[1] CBGAIN3[0] PFRAC3[0] PLAG3[6] PLAG3[5] PLAG3[4] PLAG3[3] PLAG3[2] PLAG3[1] PLAG3[0] PGAIN3[2] " +
        "PFRAC4[0] PLAG4[6] PLAG4[5] PLAG4[4] PLAG4[3] PLAG4[2] PLAG4[1] PLAG4[0] PGAIN4[2] PGAIN4[1] PGAIN4[0] CINDEX3[6] " +
        "CINDEX3[5] CINDEX3[4] CINDEX3[3] CINDEX3[2] CINDEX4[6] CINDEX4[5] CINDEX4[4] CINDEX4[3] CINDEX4[2] CINDEX4[1] CINDEX4[0] CBSIGN4[0] " +
        "CBGAIN4[3] CBGAIN4[2] CBGAIN4[1] CBGAIN4[0]";

    /// <summary>Table 2.4.7.3-1, the Rate 1/4 packet: bits 53 to 0, first sent first, each code and its bit as the table names it (CINDEX is CBINDEX).</summary>
    public const string PackingRate4 =
        "LSPV3[2] LSPV3[1] LSPV3[0] LSPV2[6] LSPV2[5] LSPV2[4] LSPV2[3] LSPV2[2] LSPV2[1] LSPV2[0] LSPV1[5] LSPV1[4] " +
        "LSPV1[3] LSPV1[2] LSPV1[1] LSPV1[0] LSPV5[5] LSPV5[4] LSPV5[3] LSPV5[2] LSPV5[1] LSPV5[0] LSPV4[5] LSPV4[4] " +
        "LSPV4[3] LSPV4[2] LSPV4[1] LSPV4[0] LSPV3[6] LSPV3[5] LSPV3[4] LSPV3[3] CBGAIN4[3] CBGAIN4[2] CBGAIN4[1] CBGAIN4[0] " +
        "CBGAIN3[3] CBGAIN3[2] CBGAIN3[1] CBGAIN3[0] CBGAIN2[3] CBGAIN2[2] CBGAIN2[1] CBGAIN2[0] CBGAIN1[3] CBGAIN1[2] CBGAIN1[1] CBGAIN1[0] " +
        "RESERVED RESERVED CBGAIN5[3] CBGAIN5[2] CBGAIN5[1] CBGAIN5[0]";

    /// <summary>Table 2.4.7.4-1, the Rate 1/8 packet: bits 19 to 0, first sent first, each code and its bit as the table names it (CINDEX is CBINDEX).</summary>
    public const string PackingRate8 =
        "CBSEED[3] LSP1[0] LSP2[0] LSP3[0] CBSEED[2] LSP4[0] LSP5[0] LSP6[0] CBSEED[1] LSP7[0] LSP8[0] LSP9[0] " +
        "CBSEED[0] LSP10[0] CBGAIN1[1] CBGAIN1[0] RESERVED RESERVED RESERVED RESERVED";
}
