using System;
using System.IO;
using System.IO.Compression;

namespace Chromaloom
{
    internal sealed partial class PsdIndex
    {
        // PSD compression IDs 2/3: one RFC 1950 stream per channel. Keep
        // decode bounded by the channel record (never the following layer).
        static byte[] DecodeZip8(BinaryReader reader,long end,int width,int height,bool prediction,byte[] reuse)
        {
            var stream=reader.BaseStream;
            long payload=end-stream.Position;
            if(payload<6||payload>int.MaxValue)throw new InvalidDataException("PSD ZIP size");
            int cmf=reader.ReadByte(),flg=reader.ReadByte();
            if((cmf&15)!=8||(cmf>>4)>7||((cmf<<8)+flg)%31!=0||(flg&32)!=0)
                throw new InvalidDataException("PSD ZIP header");
            var compressed=reader.ReadBytes((int)payload-6);
            if(compressed.Length!=payload-6)throw new EndOfStreamException();
            uint expect=unchecked((uint)I(reader));
            var data=reuse??new byte[checked(width*height)];
            using(var input=new MemoryStream(compressed,false))
            using(var z=new DeflateStream(input,CompressionMode.Decompress)){
                ReadExact(z,data,0,data.Length);
                if(z.ReadByte()!=-1)throw new InvalidDataException("PSD ZIP uncompressed size");
            }
            // Bounded chunks guard the unsigned accumulators from overflow.
            const uint mod=65521;
            uint a=1,b=0;
            for(int start=0;start<data.Length;start+=5552){
                int stop=Math.Min(data.Length,start+5552);
                for(int i=start;i<stop;i++){a+=data[i];b+=a;}
                a%=mod;b%=mod;
            }
            if((b<<16|a)!=expect)throw new InvalidDataException("PSD ZIP checksum");
            if(prediction)for(int r=0;r<height;r++){
                int offset=r*width;
                for(int x=1;x<width;x++)data[offset+x]=unchecked((byte)(data[offset+x]+data[offset+x-1]));
            }
            for(int y=0;y<height/2;y++)for(int x=0;x<width;x++){
                int i=y*width+x,j=(height-1-y)*width+x;
                byte v=data[i];data[i]=data[j];data[j]=v;
            }
            return data;
        }

        static void ReadExact(Stream stream,byte[] data,int offset,int count)
        {
            while(count>0){
                int read=stream.Read(data,offset,count);
                if(read<=0)throw new EndOfStreamException();
                offset+=read;count-=read;
            }
        }
    }
}
