// Replay the same four candidate fields against the actual b5 selector.
// Input has no correct-answer column. Only the offline evaluator sees outcomes.
using System;
using System.Globalization;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.Autonomy;
using UnityEngine;

static class ChoiceTransfer
{
    static int Choose(float[] row,int arm) {
        int count=(row.Length-2)/6;
        double now=0;
        var clock=new RoomClock(()=>new DateTime(2026,12,23,21,0,0).AddSeconds(now),()=>now);
        var elapsed=new RoomElapsed();
        var b=new RoomBalance(count);
        b.RestAttentionOwnsChanges=true;
        b.EnableChoice(row[0]);
        var input=new M18Input{ Stable=true,Free=true,LeftProgress=.12f,RightProgress=.12f,
            Drives=new CompanionDrives(.5f,.5f,.2f,.25f) };
        var lift=new StudyLift();
        for(int j=0;j<count;j++)
            b.Field[j]=new RoomBalance.Surface{Visible=true,Offset=new Vector2(row[2+j*6],row[3+j*6])};
        const int warm=120;
        for(int tick=0;tick<warm+20;tick++){
            now+=.25;
            var sample=clock.Sample();
            b.SampleQuestions(sample.ElapsedSeconds);
            b.Advance(elapsed.Step(sample,0));
            if(tick==warm)b.Interrupt(false);
            if(tick<warm && b.Target>=0){
                for(int k=0;k<5;k++)
                    b.Witness(now-.16+.04*k,5,Vector2.right,Vector2.right*11,Vector2.right*13.5f,0);
                if(b.Receipt(now+.01,5))b.Observe(0,.85f,true,false);
            }
            if(tick>=warm){
                float age=(tick-warm)*.25f;
                for(int j=0;j<count;j++)
                    b.Field[j].Change=row[4+6*j+arm]*(arm==0 ? (age==0?1:0) : Mathf.Exp(-age/12));
            }
            b.Decide(input,0,0,lift,row[1],-.8f,.8f,-.66f,1);
            if(tick>=warm && b.Target>=0)return b.Target;
        }
        return -1;
    }
    public static void Main(){
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        string line;
        while((line=Console.ReadLine())!=null){
            var row=Array.ConvertAll(line.Split(' '),float.Parse);
            if(row.Length<8 || (row.Length-2)%6!=0)throw new FormatException();
            Console.WriteLine("{0} {1} {2} {3}",Choose(row,0),Choose(row,1),Choose(row,2),Choose(row,3));
        }
    }
}
