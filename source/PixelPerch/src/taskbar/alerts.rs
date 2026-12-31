//! Private in-memory visual signals. No notification listener, text, or screenshots.
use std::time::{Instant, Duration};
use std::hash::{DefaultHasher,Hash,Hasher};

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub(super) struct Picture { id:u64, red:u16, blank:bool }
impl Picture {
    // 16x16 PBGRA. Count a compact red mark on the right, not a whole red logo.
    pub fn sample(data:&[u8])->Option<Self> {
        if data.len()!=1024 {return None}
        let mut hash=DefaultHasher::new();
        data.hash(&mut hash);
        let mut red=0;
        let mut opaque=0;
        for (n,p) in data.chunks_exact(4).enumerate(){
            if p[3]<110 {continue}
            opaque+=1;
            if n%16>=9 && !(6..10).contains(&(n/16)) && p[2]>=145 &&
                p[2].saturating_sub(p[0].max(p[1]))>60 {red+=1}
        }
        Some(Self{id:hash.finish(),red,blank:opaque<5})
    }
}

pub(super) fn chat(path:&str)->bool{
    let name=path.rsplit(['\\','/']).next().unwrap_or("");
    ["weixin.exe","wechat.exe","qq.exe","qqnt.exe","tim.exe","wxwork.exe","wecom.exe",
     "dingtalk.exe","dingtalkapp.exe","feishu.exe","lark.exe","telegram.exe","discord.exe",
     "teams.exe","ms-teams.exe","slack.exe","whatsapp.exe","wework.exe"]
        .iter().any(|s|name.eq_ignore_ascii_case(s))
}
#[derive(Default)]
pub(super) struct Signal {
    base:Option<Picture>,
    last:Option<Picture>,
    change:Option<Instant>,
    began:Option<Instant>,
    mute:Option<Instant>,
}
impl Signal {
    pub fn clear(&mut self,now:Instant){
        self.began=None;
        self.mute=Some(now);
    }
    pub fn lit(&self)->bool {self.began.is_some()}
    pub fn hold(&self,now:Instant)->bool{
        self.began.is_some_and(|at|now.duration_since(at)<Duration::from_secs(10))
    }
    pub fn expire(&mut self,now:Instant)->bool{
        if self.began.is_some_and(|at|now.duration_since(at)>=Duration::from_secs(120)){
            self.clear(now);
            return true
        }
        false
    }
    pub fn observe(&mut self,image:Picture, messenger:bool, front:bool, now:Instant){
        if self.last==Some(image){return}
        let Some(base)=self.base else{
            self.base=Some(image);self.last=Some(image);return
        };
        let fast=self.change.is_some_and(|at|now.duration_since(at)<Duration::from_millis(1800));
        self.change=Some(now);
        self.last=Some(image);
        if front || self.mute.is_some_and(|at|now.duration_since(at)<Duration::from_secs(3)){
            self.clear(now);
            if !image.blank && image.red<=base.red {self.base=Some(image);}
            return
        }
        let new_mark=image.red>=base.red+5 && image.red<=51;
        if image==base && !fast {self.began=None;return}
        // A chat client can swap its icon for an avatar, a transparent frame, or a red dot.
        // For unrelated apps require a new red corner, never a generic animation.
        if new_mark || (messenger && (image!=base || fast)) {
            self.began.get_or_insert(now);
        } else if !messenger && !new_mark {
            self.began=None;
        }
    }
}
#[cfg(test)]
mod tests{
    use super::*;
    fn pic(n:u8)->Picture{
        let mut pixels=[0u8;1024];
        for p in pixels.chunks_exact_mut(4){p.copy_from_slice(&[n,80,25,255])}
        if n==2 {for x in 11..15{for y in 1..5{let k=(16*y+x)*4;pixels[k..k+4].copy_from_slice(&[0,0,250,255])}}}
        Picture::sample(&pixels).unwrap()
    }
    #[test] fn startup_and_repeat(){let mut s=Signal::default();for _ in 0..3{s.observe(pic(2),true,false,Instant::now());assert!(!s.lit())}}
    #[test] fn blink(){let mut s=Signal::default();let t=Instant::now();s.observe(pic(0),true,false,t);s.observe(pic(1),true,false,t);s.observe(pic(0),true,false,t);assert!(s.lit() && s.hold(t));assert!(!s.hold(t+Duration::from_secs(11)));assert!(s.expire(t+Duration::from_secs(121)));assert!(!s.lit());}
    #[test] fn red_corner(){let mut s=Signal::default();for i in [0,1,2,0]{s.observe(pic(i),false,false,Instant::now());assert_eq!(s.lit(),i==2)}}
    #[test] fn cleared_when_seen(){let mut s=Signal::default();let t=Instant::now();s.observe(pic(0),true,false,t);s.observe(pic(1),true,false,t);s.clear(t);s.observe(pic(0),true,false,t);assert!(!s.lit());s.observe(pic(2),true,false,t+Duration::from_secs(4));assert!(s.lit())}
    #[test] fn ignores_front(){let mut s=Signal::default();for i in [0,2,1,2]{s.observe(pic(i),true,true,Instant::now());assert!(!s.lit())}}
    #[test] fn malformed(){assert!(Picture::sample(&[]).is_none());assert!(Picture::sample(&[255u8;1023]).is_none())}
    #[test] fn names(){assert!(chat("C:/apps/Weixin.exe"));assert!(chat("QQ.EXE"));assert!(chat("Feishu.exe"));assert!(!chat("notqq.exe"));}
}
