//! Original offline landscapes, generated locally. No remote address, config or user image input.
use super::sources::Picture;

pub const IDS: [&str; 4] = ["scene-dawn", "scene-night", "scene-mint", "scene-dusk"];

pub fn pictures() -> Vec<Picture> {
    IDS.iter().map(|&id| Picture { id: id.into(), title: String::new() }).collect()
}

type Color = [f32; 3];

fn mix(a: Color, b: Color, t: f32) -> Color {
    let t = t.clamp(0., 1.);
    std::array::from_fn(|i| a[i] + t * (b[i] - a[i]))
}

fn noise(n: u32) -> f32 {
    let h = n.wrapping_mul(0x9e3779b9);
    ((h ^ (h >> 16)).wrapping_mul(0x7feb352d) >> 8) as f32 / 16777216.
}

// A bounded, top-down 24-bit bitmap for the existing Windows decoder and JPEG writer.
pub fn landscape(id: &str, small: bool) -> Option<Vec<u8>> {
    let seed = IDS.iter().position(|&item| item == id)?;
    let (top, horizon, base, sun): (Color, Color, Color, Color) = match seed {
        0 => ([78.,138.,199.],[255.,194.,149.],[29.,41.,75.],[255.,248.,211.]),
        1 => ([9.,15.,45.],[83.,112.,187.],[8.,15.,32.],[214.,245.,255.]),
        2 => ([51.,143.,159.],[236.,241.,195.],[9.,51.,59.],[255.,255.,240.]),
        _ => ([57.,46.,116.],[250.,134.,147.],[27.,15.,54.],[255.,231.,174.]),
    };
    let (w,h): (usize,usize) = if small { (320,180) } else { (2560,1440) };
    let len = 54 + w*h*3;
    let mut data = vec![0;len];
    data[..2].copy_from_slice(b"BM");
    for (i, v) in [(2,len as i32),(10,54),(14,40),(18,w as i32),(22,-(h as i32)),(26,1 | (24<<16))] {
        data[i..i+4].copy_from_slice(&v.to_le_bytes());
    }
    let cx = [0.68,0.32,0.55,0.42][seed];
    let cy = [0.43,0.27,0.36,0.4][seed];
    let ridges: Vec<[f32;6]> = (0..w).map(|i| {
        let x = i as f32 / w as f32;
        std::array::from_fn(|j| {
            let k = (j + seed*7) as f32;
            let mut y = 0.53 + j as f32 * 0.076;
            for o in 0..8 {
                let f = 2.07_f32.powi(o);
                y += (x * (6.3 + (k*0.8).sin()*2.) * f + k*4.2 + f).sin() * 0.076 / f;
            }
            y
        })
    }).collect();
    for (y,row) in data[54..].chunks_exact_mut(w*3).enumerate() {
        let v = y as f32 / h as f32;
        let sky = mix(top,horizon,(v/0.62).powf(1.18));
        for (x,p) in row.chunks_exact_mut(3).enumerate() {
            let u = x as f32 / w as f32;
            let d = (((u-cx)*1.77778).powi(2)+(v-cy).powi(2)).sqrt();
            let mut c = mix(sky,sun,0.4/(1.+42.*d*d));
            if seed == 1 && v < 0.52 && noise((y*w+x) as u32)>0.9994 {
                c = mix(c,sun,0.68);
            }
            c = mix(c,sun,(0.074-d)*h as f32);
            for (j,&edge) in ridges[x].iter().enumerate().rev() {
                if v>=edge {
                    let tint = mix(horizon,base,0.27+j as f32*0.145);
                    c = mix(tint,horizon,(v-edge)*0.58);
                    break;
                }
            }
            let grain = (noise((x+y*w) as u32)-0.5)*2.;
            for i in 0..3 {p[2-i] = (c[i]+grain) as u8;}
        }
    }
    Some(data)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::render::image::{decode_pixels,save_cut};
    #[test]
    fn offline_previews_and_full_wallpaper_without_network_or_desktop_changes() {
        unsafe { let _ = windows::Win32::System::Com::CoInitializeEx(None, windows::Win32::System::Com::COINIT_MULTITHREADED); }
        assert!(landscape("../path",true).is_none());
        for id in IDS {
            let (w,h,px)=decode_pixels(&landscape(id,true).unwrap(),320).unwrap();
            assert_eq!((w,h,px.len()),(320,180,320*180*4));
            assert_ne!(&px[..3],&px[px.len()-4..px.len()-1]);
            assert_eq!(super::super::sources::id_of_file(&format!("{id}_1920x1080.jpg")),Some(id));
            assert!(super::super::sources::address(id,(1920,1080),true).is_none());
        }
        let dir=std::env::temp_dir().join(format!("shelf-wall-test-{}",std::process::id()));
        std::fs::create_dir(&dir).unwrap();
        let path=dir.join("preview.jpg");
        save_cut(&landscape(IDS[1],false).unwrap(),(1920,1080),&path).unwrap();
        let bytes=std::fs::read(&path).unwrap();
        std::fs::remove_file(path).unwrap();
        std::fs::remove_dir(dir).unwrap();
        assert!(super::super::sources::is_picture(&bytes));
        let (w,h,_)=decode_pixels(&bytes,1920).unwrap();
        assert_eq!((w,h),(1920,1080));
    }
}
