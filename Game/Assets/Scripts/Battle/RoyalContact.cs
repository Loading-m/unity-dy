namespace Fenghuo.Game.Battle
{
    public sealed partial class LegionFormationSystem
    {
        // The travel camera is allowed to lead the file. It cannot call out a
        // palace guard before a living attacker has reached the last courtyard.
        internal bool RoyalContact()
        {
            if(stage!=4 || !siege)return false;
            for(int i=0;i<count;i++){
                ref var unit=ref troops[i];
                if(!defending[unit.nation] && Standing(in unit) && unit.pos.y>=78f)return true;
            }
            if(show)foreach(var officer in show.Riders)
                if(!officer.preview&&!officer.retired&&!officer.inside&&!officer.sally&&officer.hp>0&&
                   !defending[officer.faction]&&officer.pos.y>=78f)return true;
            return false;
        }
    }
}
