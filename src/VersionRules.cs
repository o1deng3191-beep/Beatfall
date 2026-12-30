namespace LaneReaderV2 {
 public static class VersionRules {
    public static bool Timed(int v,int lanes){return v==343 || ((v==344 || v==360 || v==361 || v==370 || v==371 || v==372 || v==373 || v==374 || v==375 || v==378 || v==380 || v==390 || v==400) && lanes==4);}
 }
}
