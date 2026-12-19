/*
 * Created by SharpDevelop.
 * Date: 20.03.2017
 * Time: 15:11
 * 
 */
using System;

namespace EventMessenger.Model
{
    /// <summary>
    /// Description of RunAppModel.
    /// </summary>
    public class RunAppModel
    {
        /// <summary>
        /// 
        /// </summary>
        public RunAppModel()
        {

        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="name"></param>
        /// <param name="type"></param>
        /// <param name="exePath"></param>
        public RunAppModel(string exePath, string argList)
        {
            args = argList;
            AppPath = exePath;
        }

        /// <summary>
        /// 
        /// </summary>
        public string AppPath
        {
            get { return path; }
            set { path = value; }
        }
        private string path;

        /// <summary>
        /// 
        /// </summary>
        public string Arguments
        {
            get { return args; }
            set { args = value; }
        }
        private string args;

    }
}
