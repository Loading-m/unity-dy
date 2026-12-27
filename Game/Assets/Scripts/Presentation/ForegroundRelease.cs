using System;
using System.Threading;
using UnityEngine;

namespace Fenghuo.Game.Presentation
{
    // Attached only to the single, non-looping effects source. Release the
    // outgoing waveform on the mixer thread before reusing that same source.
    // The scene bed and the listener have no filter on their signal path.
    [DisallowMultipleComponent, RequireComponent(typeof(AudioSource))]
    public sealed class ForegroundRelease : MonoBehaviour
    {
        int requested,finished,serial,processing,index;
        float[] brief,full;
        void Awake(){
            int hz=AudioSettings.outputSampleRate;
            brief=Window(hz,8);
            full=Window(hz,16);
        }
        static float[] Window(int rate,int milliseconds){
            int frames=Math.Max(2,(rate*milliseconds+500)/1000);
            var gain=new float[frames];
            for(int i=0;i<frames;i++)
                gain[i]=(float)(.5+.5*Math.Cos(Math.PI*i/(frames-1)));
            return gain;
        }
        internal void Begin(bool herald){
            if(serial==int.MaxValue)serial=0;
            ++serial;
            Volatile.Write(ref requested,herald?serial:-serial);
        }
        internal bool Done=>Volatile.Read(ref finished)==Volatile.Read(ref requested);
        internal void ResetGain()=>Volatile.Write(ref requested,0);

        // No allocation, scene access, locks or logging in the DSP callback.
        void OnAudioFilterRead(float[] samples,int channels){
            int ticket=Volatile.Read(ref requested);
            if(ticket==0)return;
            if(processing!=ticket){processing=ticket;index=0;}
            float[] curve=ticket>0?full:brief;
            if(curve==null||channels<1)return;
            Fade(samples,channels,curve,ref index);
            if(index>=curve.Length)Volatile.Write(ref finished,ticket);
        }
        static void Fade(float[] samples,int channels,float[] gain,ref int frame){
            int at=0;
            while(at+channels<=samples.Length&&frame<gain.Length){
                float g=gain[frame++];
                for(int c=0;c<channels;c++)samples[at++]*=g;
            }
            if(at<samples.Length)Array.Clear(samples,at,samples.Length-at);
        }
#if UNITY_EDITOR
        public static void Verify(){
            foreach(int hz in new[]{24000,44100,48000,96000})
            foreach(int length in new[]{8,16})
            foreach(int channels in new[]{1,2,6}){
                var release=Window(hz,length);
                int frame=0,total=0;
                float prev=1;
                for(int block=0;block<release.Length+173;block+=173){
                    var a=new float[173*channels];
                    Array.Fill(a,1f);
                    Fade(a,channels,release,ref frame);
                    for(int j=0;j<a.Length;j+=channels,++total){
                        if(a[j]>prev||prev-a[j]>.009f||a[j]<0||total>=release.Length-1&&a[j]!=0)
                            throw new InvalidOperationException("Effect release edge");
                        for(int k=1;k<channels;k++)if(a[j+k]!=a[j])
                            throw new InvalidOperationException("Effect release channel timing");
                        prev=a[j];
                    }
                }
                if(prev!=0||frame!=release.Length)throw new InvalidOperationException("Incomplete effect release");
            }
        }
#endif
    }
}
