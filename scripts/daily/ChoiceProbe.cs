// Offline experiment against the shipped experiment assembly. No Player or desktop input.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.Autonomy;

class ChoiceProbe {
    const int Steps=7200;
    static void Run(int seed, int mode) {
        var random=new System.Random(seed);
        double now=0;
        var clock=new RoomClock(()=>new DateTime(2026,12,23,21,0,0).AddSeconds(now),()=>now);
        var elapsed=new RoomElapsed();
        var b=new RoomBalance(5);
        var lift=new StudyLift();
        b.RestAttentionOwnsChanges=true;
        b.EnableChoice((seed%3)*.25f);
        for(int i=0;i<4;i++){
            float x=(float)(random.NextDouble()*1.6-.8);
            b.Field[i]=new RoomBalance.Surface{Visible=true, Offset=new Vector2(x,(float)random.NextDouble()*.4f-.2f)};
        }
        b.Field[4]=new RoomBalance.Surface { Offset=new Vector2((float)random.NextDouble()*1.6f-.8f,.1f) };
        var input=new M18Input{Stable=true,Free=true,LeftProgress=.12f,RightProgress=.12f,
            Drives=new CompanionDrives(.5f,.5f,.2f,.25f)};
        int prev=-1, visits=0,late=0,busy=0,reads=0,after=0,changed=0;
        var seen=new bool[5];
        int linked=-1; float strength=0;
        bool verified=false;
        int verifiedAt=-1;
        int anchor=-1,at=-1,pre=-1,afterRead=-1,opened=0,complete=0;
        var targets=new List<string>();
        for(int i=0;i<Steps;i++){
            now+=.25;
            var sample=clock.Sample();
            b.SampleQuestions(sample.ElapsedSeconds);
            bool hidden=mode==3 && i>=240;
            b.Advance(elapsed.Step(sample,hidden?1f:0f));
            // Idealised fixation, identical cost across arms. Never call Observe without a receipt.
            int id=b.Target;
            if(!hidden && id>=0){
                for(int j=0;j<5;j++)
                    b.Witness(now-.16+.04*j,5,Vector2.right,Vector2.right*11,Vector2.right*13.5f,0);
                if(b.Receipt(now+.01,5)){
                    // All arms start identically. Pick the first revisited, already resolved surface.
                    if(i>=240 && at<0 && seen[id] && b.Questions.TryGetThread("surface-"+id,out var prior)
                        && prior.Status==RoomThreadStatus.Resolved){
                        anchor=id; at=i; pre=b.QuestionSamples;
                        // A different familiar surface moves as a consequence. Preselect by layout seed,
                        // not by score. No scheduling or target assignment.
                        for(int k=0;k<3;k++){
                            int j=(id+1+(seed+k)%3)%4;
                            if(seen[j] && b.Questions.TryGetThread("surface-"+j,out var other)
                                && other.Status==RoomThreadStatus.Resolved){ linked=j;break; }
                        }
                        if(mode>=7) strength=new float[]{.15f,.35f,.65f,1f}[(mode-7)%4];
                        // Two arms expose exactly the same extra option, with/without a changed reading.
                        if(mode==4 || mode==5)b.Field[4].Visible=true;
                    }
                    bool novel=id==anchor && (mode==2 || mode==4 || mode==6 || mode>=7);
                    // Experimental arm only. Reopen one verified new observation, never a cancellation.
                    if(mode==6 && i==at && b.Questions.Open("surface-"+id,"changed reading",b.Questions.Now)) opened++;
                    if(id==linked && i>at && !verified){verified=true;verifiedAt=i;}
                    if(mode!=0 || i<240) {
                        b.Observe(novel || (mode>=7 && mode<=10 || mode>=15) && id==linked && at>=0 ? 1 : 0,.85f,true,false);
                        reads++;
                        if(i<240)seen[id]=true;
                        if(novel)changed++;
                        if(i==at)afterRead=b.QuestionSamples;
                        if(mode==6 && novel && b.Questions.TryGetThread("surface-"+id,out var q)
                            && q.Status==RoomThreadStatus.Resolved) complete=1;
                    }
                }
            }
            if(linked>=0 && mode>=7){
                // One second exponential transient. Matched control puts the same cue at the source.
                // Arms 15-18 retain a fading hint up to the first confirmed observation.
                // Arms 19-22 retain the same hint without a decay, capped at 30 seconds.
                float age=(i-at)*.25f;
                float hint=verified || age>=30 ? 0 : mode<15 ? Mathf.Exp(-age) :
                    mode<19 ? Mathf.Exp(-age/12) : 1;
                b.Field[mode>=11 && mode<=14 ? anchor : linked].Change=strength*hint;
            }
            b.Decide(input,0,0,lift,seed%2, -.8f,.8f,-.66f,1);
            if(i>=240 && b.Target>=0)busy++;
            if(b.Target!=prev){
                if(b.Target>=0){
                    visits++;
                    if(i>=240)after++;
                    if(i>=Steps-1200)late++;
                }
                targets.Add(i+"="+b.Target);
                prev=b.Target;
            }
        }
        Console.WriteLine(string.Join(",",seed,mode,visits,after,late,busy,reads,changed,b.QuestionSamples,at,anchor,pre,afterRead,opened,complete,linked,verifiedAt,string.Join(";",targets)));
    }
    public static void Main(){
        // 0 no further readings; 1 static; 2 changed; 3 covered; 4 changed+option; 5 static+option; 6 changed+new question.
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        Console.WriteLine("seed,mode,visits,after,late,busy,reads,changed,questions,at,anchor,pre,afterRead,opened,complete,linked,verifiedAt,trace");
        for(int s=1;s<=96;s++)for(int m=0;m<=22;m++)
            if(s<=48 || m==1 || m==2 || m==8 || m==16) Run(s,m);
    }
}

