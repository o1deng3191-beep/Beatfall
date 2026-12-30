namespace LaneReaderV2 {
 public static class VersionRules {
    public static bool Timed(int v,int lanes){return v==343 || ((v==344 || v==360 || v==361 || v==370 || v==371 || v==372 || v==373 || v==374 || v==375) && lanes==4);}
 }
}